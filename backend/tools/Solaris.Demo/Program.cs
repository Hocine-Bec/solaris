using System.Diagnostics;
using System.Runtime.InteropServices;
using Infrastructure.Auth;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Solaris.Demo;

// The deployed site's demo data (docs/operations.md, Demo data).
//   seed    fills an empty, migrated database once: staff, leads, customers, installations across the pipeline, their
//           assignments and a year of production; writes the Active systems' device keys for the simulator.
//   simulate  the devices still sending: every 15 minutes, each Active system's readings since the last round, with its
//             key, to the API's telemetry endpoint, as a real gateway would.
// Settings from the environment or --Name=value: ConnectionStrings:Default, Demo:Password, Demo:DevicesPath (seed);
// Demo:ApiUrl, Demo:DevicesPath, Demo:StatePath, Demo:Once (simulate).
// In a namespace of its own, not top-level statements: the integration tests see both this tool and the API, and
// two Program classes in the global namespace would collide.
internal static class Program
{
    private const string Usage = "Usage: Solaris.Demo seed [--ConnectionStrings:Default=…] [--Demo:Password=…] [--Demo:DevicesPath=…]\n" +
                                 "       Solaris.Demo simulate [--Demo:ApiUrl=…] [--Demo:DevicesPath=…] [--Demo:StatePath=…] [--Demo:Once=true]";

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("seed" or "simulate"))
        {
            await Console.Error.WriteLineAsync(Usage);
            return 2;
        }

        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine(args[1..]).Build();
        return args[0] == "seed" ? await SeedAsync(configuration) : await SimulateAsync(configuration);
    }

    private static async Task<int> SeedAsync(IConfiguration configuration)
    {
        var (settings, problems) = DemoSettings.From(configuration);
        if (settings is null)
        {
            foreach (var problem in problems)
                await Console.Error.WriteLineAsync(problem);
            return 2;
        }

        var started = Stopwatch.StartNew();
        var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        var ct = cancel.Token;

        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(settings.ConnectionString).Options);

        // The schema is the API's: it migrates at startup, so the API runs once before the seed
        List<string> pending;
        try
        {
            pending = (await context.Database.GetPendingMigrationsAsync(ct)).ToList();
        }
        catch (NpgsqlException exception)
        {
            // The first connection: a wrong password or host is the usual reason, said in one line
            var target = new NpgsqlConnectionStringBuilder(settings.ConnectionString);
            await Console.Error.WriteLineAsync($"Can't connect to the database {target.Database} on {target.Host}:{target.Port} " +
                                               $"as {target.Username}: {exception.Message}");
            return 1;
        }
        if (pending.Count > 0)
        {
            await Console.Error.WriteLineAsync($"The database is missing {pending.Count} migration(s), from {pending[0]}: start the API once " +
                                               "(Database:MigrateOnStartup), then seed.");
            return 1;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        // One seed at a time: a second one waits here, then finds the data and stops
        await context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('solaris.demo.seed'))", ct);
        if (await Guard.WhyNotEmptyAsync(context, ct) is { } notEmpty)
        {
            await Console.Error.WriteLineAsync(notEmpty);
            return 1;
        }

        var now = DateTime.UtcNow;
        now = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        var result = await new Seeder(context, new PasswordHasher(), settings.Password, now).SeedAsync(ct);
        Console.WriteLine($"  {result.Users} staff, {result.Leads} leads, {result.Customers} customers, {result.Installations} installations " +
                          $"({started.Elapsed.TotalSeconds:0.0} s)");

        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        var (readings, days) = await DemoReadings.WriteAsync(connection, result.Devices, now, ct);
        Console.WriteLine($"  {readings:N0} readings from {result.Devices.Count} systems, {days:N0} days to add up " +
                          $"({started.Elapsed.TotalSeconds:0.0} s)");

        // The keys of the systems still Active, written before the commit and put in place after it: a failed commit leaves
        // no file naming installations that don't exist
        var draft = await DemoDevice.WriteDraftAsync(result.StillActive, settings.DevicesPath);
        await transaction.CommitAsync(ct);
        DemoDevice.Publish(draft, settings.DevicesPath);
        Console.WriteLine($"  {result.StillActive.Count} device keys in {settings.DevicesPath}");

        var sizes = await context.Database.SqlQueryRaw<long>("""
            SELECT pg_total_relation_size('energy_readings') AS "Value"
            UNION ALL SELECT pg_database_size(current_database())
            """).ToListAsync(ct);
        Console.WriteLine($"Seeded in {started.Elapsed.TotalSeconds:0.0} s. energy_readings {sizes[0]:N0} bytes, the database {sizes[1]:N0} bytes " +
                          "(pg_total_relation_size, pg_database_size).");
        Console.WriteLine($"Sign in as {Seeder.AdminEmail} (Admin) or {Seeder.TechnicianEmail} (Technician) with Demo:Password.");
        return 0;
    }

    private static async Task<int> SimulateAsync(IConfiguration configuration)
    {
        var (settings, problems) = SimulatorSettings.From(configuration);
        if (settings is null)
        {
            foreach (var problem in problems)
                await Console.Error.WriteLineAsync(problem);
            return 2;
        }
        if (!File.Exists(settings.DevicesPath))
        {
            await Console.Error.WriteLineAsync($"No devices file at {settings.DevicesPath}: seed first (Solaris.Demo seed).");
            return 1;
        }

        // Stopped by Ctrl+C, or by `docker stop` (SIGTERM), between or during rounds
        var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context => { context.Cancel = true; cancel.Cancel(); });
        var ct = cancel.Token;

        var devices = await DemoDevice.ReadAsync(settings.DevicesPath);
        var from = Simulator.StartFrom(await Simulator.ReadStateAsync(settings.StatePath, ct), DateTime.UtcNow);
        using var api = new HttpClient { BaseAddress = settings.ApiUrl, Timeout = TimeSpan.FromSeconds(60) };
        Console.WriteLine($"Simulating {devices.Count(d => !d.Silent)} systems ({devices.Count(d => d.Silent)} silent on purpose) " +
                          $"to {settings.ApiUrl}, from {from:yyyy-MM-dd HH:mm} UTC.");

        try
        {
            await Simulator.WaitForApiAsync(api, TimeSpan.FromSeconds(5), ct);
            while (true)
            {
                var now = DateTime.UtcNow;
                var round = await Simulator.SendAsync(api, devices, from, now, ct);
                Console.WriteLine($"{now:yyyy-MM-dd HH:mm} UTC: {round.Systems} systems, {round.Accepted:N0} readings stored, " +
                                  $"{round.Duplicates:N0} already there, {round.Rejected:N0} refused." +
                                  (round.KeysRefused.Count > 0 ? $" Keys refused (replaced or switched off in the app): installations {string.Join(", ", round.KeysRefused)}." : ""));
                if (round.WrongDevicesFile)
                    await Console.Error.WriteLineAsync($"  Every key was refused: {settings.DevicesPath} doesn't belong to this database " +
                                                       "(another seed wrote it). Nothing saved; seed this database again, then delete " +
                                                       $"{settings.StatePath}.");
                foreach (var failure in round.Failures)
                    await Console.Error.WriteLineAsync($"  Not sent, retried next round: {failure}");
                if (round.Complete)
                {
                    from = Simulator.SlotFloor(now);
                    await Simulator.WriteStateAsync(settings.StatePath, from, ct);
                }
                if (settings.Once)
                    return round.Complete ? 0 : 1;
                await Task.Delay(Simulator.UntilNextRound(DateTime.UtcNow), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Console.WriteLine("Stopped.");
            return 0;
        }
    }
}
