using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Application.DTOs.Telemetry;
using Domain.Entities;
using Microsoft.Extensions.Configuration;

namespace Solaris.Demo;

/// <summary>
/// What <c>simulate</c> needs, from environment variables or <c>--Name=value</c> arguments: where the API is, the
/// devices file the seed wrote, and where it keeps how far it has sent.
/// </summary>
public sealed class SimulatorSettings
{
    /// <summary><c>Demo__ApiUrl</c>: the API the readings go to, as a device would send them.</summary>
    public Uri ApiUrl { get; init; } = null!;

    /// <summary><c>Demo__DevicesPath</c>: the devices file the seed wrote (their keys).</summary>
    public string DevicesPath { get; init; } = "demo-devices.csv";

    /// <summary><c>Demo__StatePath</c>: the time it has sent everything up to; beside the devices file by default.</summary>
    public string StatePath { get; init; } = "demo-devices.csv.sent";

    /// <summary><c>Demo__Once</c>: one round, then stop (for a local run or a check); otherwise every 15 minutes.</summary>
    public bool Once { get; init; }

    public static (SimulatorSettings? Settings, IReadOnlyList<string> Problems) From(IConfiguration configuration)
    {
        var devices = configuration["Demo:DevicesPath"] is { Length: > 0 } path ? path : "demo-devices.csv";
        var problems = new List<string>();
        if (!Uri.TryCreate(configuration["Demo:ApiUrl"], UriKind.Absolute, out var api) || api.Scheme is not ("http" or "https"))
            problems.Add("Demo:ApiUrl is not an http(s) address: the API the readings go to, e.g. http://api:8080.");
        if (!bool.TryParse(configuration["Demo:Once"] ?? "false", out var once))
            problems.Add("Demo:Once is true or false.");
        var settings = new SimulatorSettings
        {
            ApiUrl = api!,
            DevicesPath = devices,
            StatePath = configuration["Demo:StatePath"] is { Length: > 0 } state ? state : devices + ".sent",
            Once = once
        };
        return (problems.Count == 0 ? settings : null, problems);
    }
}

/// <summary>
/// The demo systems' devices, still sending (5.3's simulator): each round posts every slot since the last one to
/// <c>POST /api/telemetry/readings</c> with the system's own key, as a real gateway would, in batches of up to 500
/// (FR-T1). The readings are <see cref="DemoProduction"/>'s, so they continue the seeded history. A reading sent twice
/// is counted as a duplicate and stored once (BR-T1, FR-T2), so a round that fails is simply sent again.
/// </summary>
public static class Simulator
{
    /// <summary>The device key's header (the API's <c>DeviceKeyAuthentication.Header</c>, ADR 14).</summary>
    public const string DeviceKeyHeader = "X-Device-Key";

    /// <summary>How far back a round reaches at most: inside the 30 days the API accepts (BR-T1), with a day to spare.</summary>
    public static readonly TimeSpan Oldest = TimeSpan.FromDays(29);

    /// <summary>What a round sent, and what it couldn't.</summary>
    public sealed record Round(int Systems, int Accepted, int Duplicates, int Rejected, IReadOnlyList<int> KeysRefused, IReadOnlyList<string> Failures)
    {
        /// <summary>
        /// Every system that has a working key got its readings: the next round can start where this one ended. A
        /// refused key doesn't hold it back; it won't work next time either. Unless every key was refused: then the
        /// devices file isn't this database's, and the round sent nothing.
        /// </summary>
        public bool Complete => Failures.Count == 0 && !WrongDevicesFile;

        /// <summary>
        /// Every sending system's key was refused: the devices file comes from another seed (only the keys' hashes are
        /// stored, so a seed's keys work only against its own database).
        /// </summary>
        public bool WrongDevicesFile => Systems > 0 && KeysRefused.Count == Systems;
    }

    /// <summary>
    /// Each sending system's readings from <paramref name="fromUtc"/> (no earlier than its switch-on, nor than
    /// <see cref="Oldest"/>) to <paramref name="untilUtc"/>, in batches the API takes. The silent systems send nothing.
    /// </summary>
    public static IReadOnlyList<(DemoDevice Device, IReadOnlyList<(DateTime SlotStart, int EnergyWh)[]> Batches)> Plan(
        IReadOnlyList<DemoDevice> devices, DateTime fromUtc, DateTime untilUtc)
    {
        var floor = untilUtc - Oldest;
        var from = fromUtc < floor ? floor : fromUtc;
        return devices
            .Where(d => !d.Silent)
            .Select(d => (Device: d, Batches: (IReadOnlyList<(DateTime, int)[]>)DemoProduction
                .Between(d, d.ActivatedAt > from ? d.ActivatedAt : from, untilUtc)
                .Chunk(UploadReadingsRequest.MaxReadings).ToList()))
            .Where(p => p.Batches.Count > 0)
            .ToList();
    }

    /// <summary>Sends one round; a system whose key is refused, or whose batch fails, is left for the next.</summary>
    public static async Task<Round> SendAsync(HttpClient api, IReadOnlyList<DemoDevice> devices, DateTime fromUtc, DateTime untilUtc,
        CancellationToken cancellationToken)
    {
        int systems = 0, accepted = 0, duplicates = 0, rejected = 0;
        var refused = new List<int>();
        var failures = new List<string>();
        foreach (var (device, batches) in Plan(devices, fromUtc, untilUtc))
        {
            systems++;
            foreach (var batch in batches)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "api/telemetry/readings")
                {
                    Content = JsonContent.Create(new { readings = batch.Select(r => new { slotStart = r.SlotStart, energyWh = r.EnergyWh }) })
                };
                request.Headers.Add(DeviceKeyHeader, device.DeviceKey);
                HttpResponseMessage response;
                try
                {
                    response = await api.SendAsync(request, cancellationToken);
                }
                catch (HttpRequestException exception)
                {
                    failures.Add($"installation {device.InstallationId}: {exception.Message}");
                    break;
                }
                using (response)
                {
                    // Its key was replaced, or the system switched off, in the app: a visitor may do either
                    if (response.StatusCode == HttpStatusCode.Unauthorized)
                    {
                        refused.Add(device.InstallationId);
                        break;
                    }
                    if (!response.IsSuccessStatusCode)
                    {
                        failures.Add($"installation {device.InstallationId}: {(int)response.StatusCode} {response.ReasonPhrase}");
                        break;
                    }
                    var answer = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
                    accepted += answer.GetProperty("accepted").GetInt32();
                    duplicates += answer.GetProperty("duplicates").GetInt32();
                    rejected += answer.GetProperty("rejected").GetArrayLength();
                }
            }
        }
        return new Round(systems, accepted, duplicates, rejected, refused, failures);
    }

    /// <summary>
    /// Where the first round starts: where the last one ended, or, with no record of it (a first run, or a host whose
    /// disk doesn't survive a restart), as far back as a round reaches. What was already sent counts as duplicates and
    /// is stored once (BR-T1), so no gap is left, whatever happened while it was stopped.
    /// </summary>
    public static DateTime StartFrom(DateTime? sentUntilUtc, DateTime nowUtc) => sentUntilUtc ?? nowUtc - Oldest;

    /// <summary>
    /// Waits until the API answers <c>/health/live</c>, trying again every <paramref name="every"/>: started beside it
    /// (the Render image), the simulator would otherwise send its first round before the API listens.
    /// </summary>
    public static async Task WaitForApiAsync(HttpClient api, TimeSpan every, CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                using var response = await api.GetAsync("health/live", cancellationToken);
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
                // Not listening yet
            }
            await Task.Delay(every, cancellationToken);
        }
    }

    /// <summary>The start of the slot under way: everything before it has ended and can be sent.</summary>
    public static DateTime SlotFloor(DateTime utc) =>
        new(utc.Ticks - utc.Ticks % EnergyReading.Slot.Ticks, DateTimeKind.Utc);

    /// <summary>How long until a minute after the next quarter hour, when another slot has ended.</summary>
    public static TimeSpan UntilNextRound(DateTime utc) => SlotFloor(utc) + EnergyReading.Slot + TimeSpan.FromMinutes(1) - utc;

    /// <summary>The time the last complete round sent up to; null before the first.</summary>
    public static async Task<DateTime?> ReadStateAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
            return null;
        var text = (await File.ReadAllTextAsync(path, cancellationToken)).Trim();
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at.ToUniversalTime() : null;
    }

    /// <summary>Records how far it has sent, through a file beside it, so a reader never sees half a write.</summary>
    public static async Task WriteStateAsync(string path, DateTime sentUntilUtc, CancellationToken cancellationToken)
    {
        var draft = path + ".draft";
        await File.WriteAllTextAsync(draft, sentUntilUtc.ToString("O", CultureInfo.InvariantCulture), cancellationToken);
        File.Move(draft, path, overwrite: true);
    }
}
