using System.Net.Http.Json;
using System.Text.Json;
using Domain.Common;
using FluentAssertions;
using IntegrationTests.Api;
using Microsoft.EntityFrameworkCore;
using Solaris.Demo;
using Solaris.Simulation;
using TestUtilities.Database;

namespace IntegrationTests.Demo;

// The readings simulator against the real API: its rounds go through the telemetry endpoint with each system's key,
// as a gateway's would (FR-T1, BR-T1, BR-T2).
public class SimulatorTests(PostgresFixture database) : ApiTestBase(database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A switched-on installation as the demo file names it: its id and the key the switch-on gave.</summary>
    private async Task<DemoDevice> ADeviceAsync(string street = "100 Congress Ave")
    {
        var (_, id, switchedOn) = await SwitchedOnAsync(street);
        var key = (await switchedOn.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("issuedKey").GetString()!;
        // Switched on two days ago, so the round's hours are all after it
        var at = DateTime.UtcNow.AddDays(-2);
        await Context.Database.ExecuteSqlAsync($"UPDATE installations SET activated_at = {at}, status_changed_at = {at} WHERE id = {id}", Ct);
        return new DemoDevice(id, key, 8.4m, "TX", UsTimeZones.Central, SystemCondition.Healthy, at, null);
    }

    [Fact]
    public async Task ARound_StoresEachSystemsReadings_AndTheSameRoundAgainStoresNothingNew()
    {
        // Arrange
        var device = await ADeviceAsync();
        var until = DateTime.UtcNow;
        var from = until.AddHours(-6);
        var expected = Simulator.Plan([device], from, until).Single().Batches.Sum(b => b.Length);

        // Act
        var first = await Simulator.SendAsync(CreateClient(), [device], from, until, Ct);
        var again = await Simulator.SendAsync(CreateClient(), [device], from, until, Ct);

        // Assert - every slot stored once, none refused; sent twice, counted as duplicates (FR-T2)
        (first.Accepted, first.Duplicates, first.Rejected, first.Complete).Should().Be((expected, 0, 0, true));
        (again.Accepted, again.Duplicates).Should().Be((0, expected));
        (await Context.EnergyReadings.CountAsync(r => r.InstallationId == device.InstallationId, Ct)).Should().Be(expected);
    }

    [Fact]
    public async Task ARound_ARefusedKey_IsReported_AndTheOthersStillSend()
    {
        // Arrange - one system whose key was replaced in the app since the seed, one silent on purpose
        var good = await ADeviceAsync();
        var replaced = (await ADeviceAsync("2 Other St")) with { DeviceKey = "sol_dk_notakey_000000000000000000000000000000" };
        var silent = (await ADeviceAsync("3 Quiet Ln")) with { Silent = true, SilentSince = DateTime.UtcNow.AddDays(-1) };

        // Act
        var round = await Simulator.SendAsync(CreateClient(), [good, replaced, silent], DateTime.UtcNow.AddHours(-3), DateTime.UtcNow, Ct);

        // Assert - the refused key named, the round still complete (it won't work next time either), the silent one quiet
        round.KeysRefused.Should().Equal(replaced.InstallationId);
        round.Complete.Should().BeTrue();
        round.Systems.Should().Be(2);
        (await Context.EnergyReadings.Select(r => r.InstallationId).Distinct().ToListAsync(Ct)).Should().Equal(good.InstallationId);
    }

    [Fact]
    public async Task ARound_EveryKeyRefused_IsAWrongDevicesFile_AndNotComplete()
    {
        // Arrange - a devices file another seed wrote: neither key is this database's
        var first = (await ADeviceAsync()) with { DeviceKey = "sol_dk_notakey_000000000000000000000000000001" };
        var second = (await ADeviceAsync("2 Other St")) with { DeviceKey = "sol_dk_notakey_000000000000000000000000000002" };

        // Act
        var round = await Simulator.SendAsync(CreateClient(), [first, second], DateTime.UtcNow.AddHours(-3), DateTime.UtcNow, Ct);

        // Assert - not complete, so its progress isn't saved and the gap is sent once the right file is back
        round.KeysRefused.Should().Equal(first.InstallationId, second.InstallationId);
        (round.WrongDevicesFile, round.Complete).Should().Be((true, false));
        (await Context.EnergyReadings.CountAsync(Ct)).Should().Be(0);
    }
}
