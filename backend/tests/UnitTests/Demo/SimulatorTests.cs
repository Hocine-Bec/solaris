using Domain.Common;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Solaris.Demo;
using Solaris.Simulation;

namespace UnitTests.Demo;

// The readings simulator's rounds: what it sends, from where, and when it runs next.
public class SimulatorTests
{
    private static readonly DateTime Until = new(2026, 11, 28, 10, 16, 30, DateTimeKind.Utc);

    private static DemoDevice Device(int id, DateTime activatedAt, bool silent = false) =>
        new(id, $"key-{id}", 8.2m, "AZ", UsTimeZones.Arizona, SystemCondition.Healthy, activatedAt, silent ? Until.AddDays(-3) : null, silent);

    [Fact]
    public void Plan_EachSystemFromWhereTheLastRoundEnded_TheSilentOnesNothing()
    {
        var on = Device(1, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var silent = Device(2, on.ActivatedAt, silent: true);

        var plan = Simulator.Plan([on, silent], Until.AddHours(-2), Until);

        plan.Should().ContainSingle().Which.Device.Should().Be(on);
        var slots = plan[0].Batches.SelectMany(b => b).Select(r => r.SlotStart).ToList();
        // From 08:16:30, the first slot that starts after it; up to 10:00, the last that has ended by 10:16:30
        slots.Should().Equal(Enumerable.Range(0, 7).Select(n => new DateTime(2026, 11, 28, 8, 30, 0, DateTimeKind.Utc).AddMinutes(15 * n)));
    }

    [Fact]
    public void Plan_ALongGap_InBatchesTheApiTakes_NothingOlderThanItAccepts_NorBeforeTheSwitchOn()
    {
        var old = Device(1, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var recent = Device(2, Until.AddDays(-2));

        var plan = Simulator.Plan([old, recent], Until.AddDays(-60), Until);

        var oldSlots = plan[0].Batches.SelectMany(b => b).ToList();
        plan[0].Batches.Should().OnlyContain(b => b.Length <= 500);
        oldSlots[0].SlotStart.Should().BeOnOrAfter(Until - Simulator.Oldest);
        oldSlots.Select(r => r.SlotStart).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        plan[1].Batches.SelectMany(b => b).First().SlotStart.Should().BeOnOrAfter(recent.ActivatedAt);
    }

    [Fact]
    public void Rounds_StartAMinuteAfterEachQuarterHour_AndTheNextOneResumesAtTheSlotUnderWay()
    {
        Simulator.SlotFloor(Until).Should().Be(new DateTime(2026, 11, 28, 10, 15, 0, DateTimeKind.Utc));
        Simulator.UntilNextRound(Until).Should().Be(TimeSpan.FromMinutes(14.5));
    }

    [Fact]
    public async Task TheFirstRound_WaitsUntilTheApiAnswers()
    {
        // Not listening, then starting (503), then up
        var api = new StartingApi();

        await Simulator.WaitForApiAsync(new HttpClient(api) { BaseAddress = new Uri("http://api:8080/") }, TimeSpan.Zero,
            TestContext.Current.CancellationToken);

        api.Calls.Should().Be(3);
        api.Paths.Should().OnlyContain(p => p == "/health/live");
    }

    private sealed class StartingApi : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            return ++Calls switch
            {
                1 => throw new HttpRequestException("Connection refused"),
                2 => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable)),
                _ => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK))
            };
        }
    }

    [Fact]
    public void TheFirstRound_StartsWhereTheLastEnded_OrAsFarBackAsARoundReaches()
    {
        var sentUntil = Until.AddHours(-1);

        Simulator.StartFrom(sentUntil, Until).Should().Be(sentUntil);
        Simulator.StartFrom(null, Until).Should().Be(Until - Simulator.Oldest);
    }

    [Fact]
    public void ARound_IsComplete_UnlessASystemFailed_OrEveryKeyWasRefused()
    {
        static Simulator.Round Round(int systems, int[] refused, string[]? failures = null) =>
            new(systems, 0, 0, 0, refused, failures ?? []);

        Round(3, [2]).Complete.Should().BeTrue();
        Round(3, [], ["installation 1: 503 Service Unavailable"]).Complete.Should().BeFalse();
        Round(3, [1, 2, 3]).Should().Match<Simulator.Round>(r => r.WrongDevicesFile && !r.Complete);
        Round(0, []).Should().Match<Simulator.Round>(r => !r.WrongDevicesFile && r.Complete);
    }

    [Fact]
    public void Settings_WithoutTheApi_AreRefused_AndTheStateSitsBesideTheDevicesFile()
    {
        static IConfiguration Config(params (string, string)[] values) =>
            new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Item1, v.Item2))).Build();

        SimulatorSettings.From(Config()).Problems.Should().ContainSingle(p => p.Contains("Demo:ApiUrl"));
        SimulatorSettings.From(Config(("Demo:ApiUrl", "ftp://api"))).Settings.Should().BeNull();
        var (settings, _) = SimulatorSettings.From(Config(("Demo:ApiUrl", "http://api:8080"), ("Demo:DevicesPath", "/demo/devices.csv")));
        settings!.StatePath.Should().Be("/demo/devices.csv.sent");
        settings.Once.Should().BeFalse();
    }

    [Fact]
    public async Task DevicesFile_ReadBack_KeepsEachSystem_AndTheSilentOnesStaySilent()
    {
        var path = Path.Combine(Path.GetTempPath(), $"solaris-devices-{Guid.NewGuid():N}.csv");
        var on = Device(1, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var silent = Device(2, on.ActivatedAt, silent: true);
        try
        {
            DemoDevice.Publish(await DemoDevice.WriteDraftAsync([on, silent], path), path);

            var read = await DemoDevice.ReadAsync(path);

            read.Should().Equal(on, silent);
            Simulator.Plan(read, Until.AddHours(-1), Until).Select(p => p.Device.InstallationId).Should().Equal(1);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
