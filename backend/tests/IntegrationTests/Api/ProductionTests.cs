using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domain.Common;
using Domain.Entities;
using Domain.Enums;
using FluentAssertions;
using Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TestUtilities.Database;

namespace IntegrationTests.Api;

// The production views (FR-P2 to FR-P5) over real readings, added up by the rollup job as ingestion would have them.
public class ProductionTests(PostgresFixture database) : ApiTestBase(database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The day the fleet endpoint will pick: the last one finished in every zone these installations are in.</summary>
    private static DateOnly FleetDay(params string[] zones) =>
        LocalDays.LastDayEndedEverywhere(zones.Length == 0 ? [UsTimeZones.Central] : zones, DateTime.UtcNow);

    /// <summary>
    /// Backdates a switch-on, so the system was already producing on the day a view asks about. Through the API a
    /// system is switched on now, and the fleet's day has already ended.
    /// </summary>
    private async Task ActiveSinceAsync(int installationId, int daysAgo)
    {
        var at = DateTime.UtcNow.AddDays(-daysAgo);
        await Context.Database.ExecuteSqlAsync(
            $"UPDATE installations SET activated_at = {at}, status_changed_at = {at} WHERE id = {installationId}", Ct);
        Context.ChangeTracker.Clear();
    }

    /// <summary>
    /// Readings written straight into the table: the endpoint sums whatever is there, and a device's own upload is
    /// limited to 30 days and 500 at a time (BR-T1), which these tests aren't about.
    /// </summary>
    /// <summary>The day's readings, spread over <paramref name="slots"/>; returns the kWh written, each slot rounded to a whole Wh.</summary>
    private async Task<decimal> GiveReadingsAsync(int installationId, DateOnly day, string zone, decimal totalKwh, int slots = 40)
    {
        var (fromUtc, _) = LocalDays.WindowUtc(day, zone);
        var each = (int)Math.Round(totalKwh * EnergyReading.WhPerKwh / slots);
        for (var n = 0; n < slots; n++)
            Context.EnergyReadings.Add(new EnergyReading
            {
                InstallationId = installationId,
                // From 06:00 local, so every reading is inside the day whatever its length
                SlotStart = fromUtc.AddHours(6).AddMinutes(15 * n),
                EnergyWh = each
            });
        await Context.SaveChangesAsync(Ct);
        Context.ChangeTracker.Clear();

        // The views read the daily rollups: the day is marked as the ingestion marks it, and added up by the job
        await Context.Database.ExecuteSqlAsync(
            $"INSERT INTO production_dirty_days (installation_id, day) VALUES ({installationId}, {day}) ON CONFLICT DO NOTHING", Ct);
        using var scope = ApiServices.CreateScope();
        await scope.ServiceProvider.GetRequiredService<RollupJob>().RunAsync(Ct);
        return (decimal)each * slots / EnergyReading.WhPerKwh;
    }

    private async Task<JsonElement> FleetAsync(HttpClient admin) =>
        await OkJsonAsync(admin.GetAsync("/api/production/fleet", Ct));

    private static int CountOf(JsonElement fleet, string health) =>
        fleet.GetProperty("counts").EnumerateArray().Single(c => c.GetProperty("health").GetString() == health)
            .GetProperty("count").GetInt32();

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd");

    private static DateOnly DayOf(JsonElement row) => DateOnly.Parse(row.GetProperty("day").GetString()!);

    /// <summary>Puts an installation's address in another state: what it should make, and where the map counts it.</summary>
    private async Task MoveToStateAsync(int installationId, string state)
    {
        await Context.Database.ExecuteSqlAsync(
            $"UPDATE addresses SET state = {state} WHERE id = (SELECT address_id FROM installations WHERE id = {installationId})", Ct);
        Context.ChangeTracker.Clear();
    }

    /// <summary>Switches a system off at a moment in the past, as Deactivate would have then.</summary>
    private async Task SwitchedOffAsync(int installationId, DateTime at)
    {
        await Context.Database.ExecuteSqlAsync(
            $"UPDATE installations SET status = 'Deactivated', status_changed_at = {at} WHERE id = {installationId}", Ct);
        Context.ChangeTracker.Clear();
    }

    /// <summary>
    /// Eleven systems, enough for a fleet's median (ADR 15), and two days: on the clear one ten made what they should and
    /// one made half; on the storm the ten made 30% and the one 15%. Eleven quote forms is past the limit per address
    /// (BR-S1), so the API runs with it off, as the measurement runs do.
    /// </summary>
    /// <summary>
    /// Eleven systems: ten keep the table's pace on a clear day and make 30% of it in a storm the next, one makes half of
    /// that both days. <c>Pace</c> is the ten's ratio each day, as written (each slot a whole Wh).
    /// </summary>
    private async Task<(HttpClient Admin, List<int> Ids, DateOnly Clear, DateOnly Storm, (decimal Clear, decimal Storm) Pace)>
        ClearDayThenStormAsync()
    {
        CreateClient(environment: "Development",
            settings: new Dictionary<string, string> { ["RateLimiting:Enabled"] = "false" }).Dispose();
        var (admin, first, _) = await SwitchedOnAsync();
        var ids = new List<int> { first };
        for (var n = 2; n <= 11; n++)
            ids.Add((await SwitchedOnAsync($"{n} Storm Ln")).Id);
        foreach (var id in ids)
            await ActiveSinceAsync(id, 10);

        var storm = FleetDay();
        var clear = storm.AddDays(-1);
        var pace = new Dictionary<DateOnly, decimal>();
        foreach (var (day, kept, lagged) in new[] { (clear, 1.00m, 0.50m), (storm, 0.30m, 0.15m) })
        {
            var expected = Production.ExpectedKwh(8.4m, "TX", day.Month);
            foreach (var id in ids.Take(10))
                pace[day] = await GiveReadingsAsync(id, day, UsTimeZones.Central, expected * kept) / expected;
            await GiveReadingsAsync(ids[10], day, UsTimeZones.Central, expected * lagged);
        }
        return (admin, ids, clear, storm, (pace[clear], pace[storm]));
    }

    [Fact]
    public async Task FR_P2_TheFleetsDay_CountsEveryHealth_AndNamesTheWorst()
    {
        // Arrange - one system that kept up and one that made almost nothing, on the same day
        var (admin, good, _) = await SwitchedOnAsync();
        var (_, poor, _) = await SwitchedOnAsync("2 Other St");
        var day = FleetDay();
        foreach (var id in new[] { good, poor })
            await ActiveSinceAsync(id, 10);
        var expected = Production.ExpectedKwh(8.4m, "TX", day.Month);
        await GiveReadingsAsync(good, day, UsTimeZones.Central, expected);
        await GiveReadingsAsync(poor, day, UsTimeZones.Central, expected * 0.1m);

        // Act
        var fleet = await FleetAsync(admin);

        // Assert - two systems, both reported, judged against their own expected production (a fleet of two is too
        // few for a median, ADR 15)
        fleet.GetProperty("day").GetString().Should().Be(day.ToString("yyyy-MM-dd"));
        (fleet.GetProperty("installations").GetInt32(), fleet.GetProperty("reporting").GetInt32()).Should().Be((2, 2));
        fleet.GetProperty("fleetMedianRatio").ValueKind.Should().Be(JsonValueKind.Null);
        (CountOf(fleet, "Excellent"), CountOf(fleet, "Critical"), CountOf(fleet, "Offline")).Should().Be((1, 1, 0));
        var worst = fleet.GetProperty("worst").EnumerateArray().Single();
        worst.GetProperty("installationId").GetInt32().Should().Be(poor);
        worst.GetProperty("health").GetString().Should().Be("Critical");
        worst.GetProperty("customerName").GetString().Should().Be("Jane Doe");
    }

    [Fact]
    public async Task BR_P2_ASystemThatSaidNothing_IsOffline_AndComesFirstAmongTheWorst()
    {
        // Arrange
        var (admin, reporting, _) = await SwitchedOnAsync();
        var (_, silent, _) = await SwitchedOnAsync("2 Other St");
        var day = FleetDay();
        foreach (var id in new[] { reporting, silent })
            await ActiveSinceAsync(id, 10);
        await GiveReadingsAsync(reporting, day, UsTimeZones.Central, Production.ExpectedKwh(8.4m, "TX", day.Month) * 0.5m);

        // Act
        var fleet = await FleetAsync(admin);

        // Assert
        (fleet.GetProperty("installations").GetInt32(), fleet.GetProperty("reporting").GetInt32()).Should().Be((2, 1));
        CountOf(fleet, "Offline").Should().Be(1);
        var worst = fleet.GetProperty("worst").EnumerateArray().ToList();
        worst.Should().HaveCount(2);
        worst[0].GetProperty("installationId").GetInt32().Should().Be(silent);
        worst[0].GetProperty("health").GetString().Should().Be("Offline");
        worst[0].GetProperty("actualKwh").GetDecimal().Should().Be(0m);
        worst[0].GetProperty("ratio").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task BR_P4_OnceSwitchedOn_TheTimeZoneCantChange()
    {
        // Arrange - its readings are already counted in its days: moving the zone would move every day's hours
        var (admin, id, _) = await SwitchedOnAsync();

        // Act
        var moved = await Change(admin, HttpMethod.Put, $"/api/installations/{id}/time-zone", new { timeZone = "America/Denver" });

        // Assert
        await ShouldBeProblemAsync(moved, HttpStatusCode.Conflict, "installation.fixed");
        (await Context.Installations.AsNoTracking().SingleAsync(i => i.Id == id, Ct)).TimeZone.Should().Be(UsTimeZones.Central);
    }

    [Fact]
    public async Task BR_P2_ARowAddedUpFromNoReadings_IsOfflineToo()
    {
        // Arrange - a day's row that holds nothing (its readings went after it was added up): the same as no row
        var (admin, id, _) = await SwitchedOnAsync();
        var day = FleetDay();
        await ActiveSinceAsync(id, 10);
        await Context.Database.ExecuteSqlAsync($"""
            INSERT INTO energy_production (installation_id, day, actual_wh, reading_count, computed_at)
            VALUES ({id}, {day}, 0, 0, now())
            """, Ct);

        // Act
        var fleet = await FleetAsync(admin);

        // Assert
        (fleet.GetProperty("reporting").GetInt32(), CountOf(fleet, "Offline")).Should().Be((0, 1));
    }

    [Fact]
    public async Task ADR15_WithTenSystemsReporting_HealthIsMeasuredAgainstTheFleet()
    {
        // Arrange - eleven systems on a dark day: ten made a fifth of the table, one made a twentieth. Eleven quote
        // forms is past the limit per address (BR-S1), so the API runs with it off, as the measurement runs do.
        CreateClient(environment: "Development",
            settings: new Dictionary<string, string> { ["RateLimiting:Enabled"] = "false" }).Dispose();
        var (admin, first, _) = await SwitchedOnAsync();
        var ids = new List<int> { first };
        for (var n = 2; n <= 11; n++)
            ids.Add((await SwitchedOnAsync($"{n} Dark Day Ln")).Id);
        var day = FleetDay();
        foreach (var id in ids)
            await ActiveSinceAsync(id, 10);
        var expected = Production.ExpectedKwh(8.4m, "TX", day.Month);
        var pace = 0m;
        foreach (var id in ids.Take(10))
            pace = await GiveReadingsAsync(id, day, UsTimeZones.Central, expected * 0.20m) / expected;
        await GiveReadingsAsync(ids[10], day, UsTimeZones.Central, expected * 0.05m);

        // Act
        var fleet = await FleetAsync(admin);

        // Assert - the ten that kept pace are Excellent though they made a fifth of the table; the one that didn't
        // is Critical
        fleet.GetProperty("reporting").GetInt32().Should().Be(11);
        // A fifth of the table, as written (each slot a whole Wh)
        fleet.GetProperty("fleetMedianRatio").GetDecimal().Should().BeApproximately(pace, 0.000001m);
        (CountOf(fleet, "Excellent"), CountOf(fleet, "Critical")).Should().Be((10, 1));
        fleet.GetProperty("worst").EnumerateArray().Single().GetProperty("installationId").GetInt32().Should().Be(ids[10]);
    }

    [Fact]
    public async Task FR_P2_ADayStillRunningOutWest_IsNotCounted()
    {
        // Arrange - two systems, one in Hawaii, where the day ends five hours after Texas's
        var (admin, texas, _) = await SwitchedOnAsync();
        var (_, hawaii, _) = await SwitchedOnAsync("2 Island Rd");
        await Context.Database.ExecuteSqlAsync($"UPDATE installations SET time_zone = 'Pacific/Honolulu' WHERE id = {hawaii}", Ct);

        // Act
        var fleet = await FleetAsync(admin);

        // Assert - the day shown is the last one finished in Hawaii too, never the one still running there
        var day = DateOnly.Parse(fleet.GetProperty("day").GetString()!);
        day.Should().Be(LocalDays.LastDayEndedEverywhere([UsTimeZones.Central, UsTimeZones.Hawaii], DateTime.UtcNow));
        day.Should().BeOnOrBefore(LocalDays.LastDayEnded(UsTimeZones.Central, DateTime.UtcNow));
        texas.Should().NotBe(hawaii);
    }

    [Fact]
    public async Task FR_P2_WithNoActiveInstallations_TheDashboardIsEmpty_NotAFailure()
    {
        var admin = await CreateClientAsAsync(UserRole.Admin);

        var fleet = await FleetAsync(admin);

        fleet.GetProperty("installations").GetInt32().Should().Be(0);
        fleet.GetProperty("worst").GetArrayLength().Should().Be(0);
        fleet.GetProperty("counts").GetArrayLength().Should().Be(5);
        CountOf(fleet, "Offline").Should().Be(0);
    }

    [Fact]
    public async Task FR_P3_AMonth_ListsItsEndedDays_FromTheDayItWasSwitchedOn()
    {
        // Arrange
        var (admin, id, _) = await SwitchedOnAsync();
        var day = LocalDays.LastDayEnded(UsTimeZones.Central, DateTime.UtcNow);
        await ActiveSinceAsync(id, 60);
        await GiveReadingsAsync(id, day, UsTimeZones.Central, 30m);

        // Act
        var month = await OkJsonAsync(admin.GetAsync($"/api/production/installations/{id}/years/{day.Year}/months/{day.Month}", Ct));

        // Assert - switched on 60 days ago, so every day of the month is listed, in order, up to the last one that has
        // ended there: the day under way and the days to come aren't days that made nothing
        var days = month.GetProperty("days").EnumerateArray().ToList();
        days.Select(DayOf).Should().Equal(Enumerable.Range(1, day.Day).Select(d => new DateOnly(day.Year, day.Month, d)));
        var its = days.Single(d => DayOf(d) == day);
        its.GetProperty("actualKwh").GetDecimal().Should().Be(30m);
        its.GetProperty("expectedKwh").GetDecimal().Should().Be(Production.ExpectedKwh(8.4m, "TX", day.Month));
        month.GetProperty("actualKwh").GetDecimal().Should().Be(30m);
        month.GetProperty("expectedKwh").GetDecimal().Should().Be(Production.ExpectedKwh(8.4m, "TX", day.Month) * day.Day);
    }

    [Fact]
    public async Task FR_P3_ADayWithNoReadings_IsNotReported_AndOffline()
    {
        // Arrange - readings on the last day that ended, none the day before
        var (admin, id, _) = await SwitchedOnAsync();
        var day = LocalDays.LastDayEnded(UsTimeZones.Central, DateTime.UtcNow);
        await ActiveSinceAsync(id, 60);
        await GiveReadingsAsync(id, day, UsTimeZones.Central, Production.ExpectedKwh(8.4m, "TX", day.Month));

        // Act
        var month = await OkJsonAsync(admin.GetAsync(
            $"/api/production/installations/{id}/years/{day.AddDays(-1).Year}/months/{day.AddDays(-1).Month}", Ct));

        // Assert - a day with no readings isn't a day that made 0 kWh: it is marked, and Offline
        var silent = month.GetProperty("days").EnumerateArray().Single(d => DayOf(d) == day.AddDays(-1));
        silent.GetProperty("reported").GetBoolean().Should().BeFalse();
        silent.GetProperty("health").GetString().Should().Be("Offline");
        silent.GetProperty("actualKwh").GetDecimal().Should().Be(0m);
        var year = await OkJsonAsync(admin.GetAsync($"/api/production/installations/{id}/years/{day.Year}", Ct));
        var reported = year.GetProperty("days").EnumerateArray().Single(d => DayOf(d) == day);
        reported.GetProperty("reported").GetBoolean().Should().BeTrue();
        reported.GetProperty("health").GetString().Should().Be("Excellent");
    }

    [Fact]
    public async Task ADR15_ASystemsDays_AreJudgedAgainstTheFleet_AsTheDashboardJudgesThem()
    {
        // Arrange
        var (admin, ids, _, storm, _) = await ClearDayThenStormAsync();

        // Act
        var keptPace = await OkJsonAsync(admin.GetAsync($"/api/production/installations/{ids[0]}/years/{storm.Year}/months/{storm.Month}", Ct));
        var lagged = await OkJsonAsync(admin.GetAsync($"/api/production/installations/{ids[10]}/years/{storm.Year}", Ct));
        var fleet = await FleetAsync(admin);

        // Assert - on the storm, the system that made 30% with everyone else is Excellent, the one that made half of
        // that is Critical; the same as the fleet's page says of that day
        string HealthOn(JsonElement view) =>
            view.GetProperty("days").EnumerateArray().Single(d => DayOf(d) == storm).GetProperty("health").GetString()!;
        HealthOn(keptPace).Should().Be("Excellent");
        HealthOn(lagged).Should().Be("Critical");
        var worst = fleet.GetProperty("worst").EnumerateArray().Single();
        (worst.GetProperty("installationId").GetInt32(), worst.GetProperty("health").GetString()).Should().Be((ids[10], "Critical"));
    }

    [Fact]
    public async Task FR_P4_AYear_TotalsEveryMonth_EvenTheEmptyOnes()
    {
        // Arrange
        var (admin, id, _) = await SwitchedOnAsync();
        var day = LocalDays.LastDayEnded(UsTimeZones.Central, DateTime.UtcNow);
        await ActiveSinceAsync(id, 60);
        await GiveReadingsAsync(id, day, UsTimeZones.Central, 42m);

        // Act
        var year = await OkJsonAsync(admin.GetAsync($"/api/production/installations/{id}/years/{day.Year}", Ct));

        // Assert
        var months = year.GetProperty("months").EnumerateArray().ToList();
        months.Should().HaveCount(12);
        months.Select(m => m.GetProperty("month").GetInt32()).Should().Equal(Enumerable.Range(1, 12));
        months.Single(m => m.GetProperty("month").GetInt32() == day.Month).GetProperty("actualKwh").GetDecimal().Should().Be(42m);
        year.GetProperty("actualKwh").GetDecimal().Should().Be(42m);
        // It only produced from the day it was switched on, so the months before that expect nothing of it
        var switchedOn = LocalDays.LocalDateOf(DateTime.UtcNow.AddDays(-60), UsTimeZones.Central);
        months.Where(m => m.GetProperty("month").GetInt32() < switchedOn.Month)
            .Should().OnlyContain(m => m.GetProperty("expectedKwh").GetDecimal() == 0m);
    }

    [Fact]
    public async Task FR_P4_AYear_CarriesItsEndedDays_ThatAddUpToItsMonths()
    {
        // Arrange
        var (admin, id, _) = await SwitchedOnAsync();
        var day = LocalDays.LastDayEnded(UsTimeZones.Central, DateTime.UtcNow);
        await ActiveSinceAsync(id, 60);
        await GiveReadingsAsync(id, day, UsTimeZones.Central, 42m);

        // Act
        var year = await OkJsonAsync(admin.GetAsync($"/api/production/installations/{id}/years/{day.Year}", Ct));

        // Assert - every day from the switch-on (or 1 January) to the last that has ended, and each month is its days
        var switchedOn = LocalDays.LocalDateOf(DateTime.UtcNow.AddDays(-60), UsTimeZones.Central);
        var first = switchedOn.Year == day.Year ? switchedOn : new DateOnly(day.Year, 1, 1);
        var days = year.GetProperty("days").EnumerateArray().ToList();
        days.Select(DayOf).Should().Equal(Enumerable.Range(0, day.DayNumber - first.DayNumber + 1).Select(first.AddDays));
        foreach (var month in year.GetProperty("months").EnumerateArray())
        {
            var its = days.Where(d => DayOf(d).Month == month.GetProperty("month").GetInt32()).ToList();
            month.GetProperty("actualKwh").GetDecimal().Should().Be(its.Sum(d => d.GetProperty("actualKwh").GetDecimal()));
            month.GetProperty("expectedKwh").GetDecimal().Should().Be(its.Sum(d => d.GetProperty("expectedKwh").GetDecimal()));
        }
    }

    [Fact]
    public async Task FR_P2_TheFleetsDay_TotalsWhatItMade_AndCountsEachState()
    {
        // Arrange - one system in Texas that made 20 kWh, one in Arizona that said nothing
        var (admin, texas, _) = await SwitchedOnAsync();
        var (_, arizona, _) = await SwitchedOnAsync("2 Desert Rd");
        await MoveToStateAsync(arizona, "AZ");
        var day = FleetDay();
        foreach (var id in new[] { texas, arizona })
            await ActiveSinceAsync(id, 10);
        await GiveReadingsAsync(texas, day, UsTimeZones.Central, 20m);

        // Act
        var fleet = await FleetAsync(admin);

        // Assert - what it should have made counts the silent system too; each state counts its own systems
        fleet.GetProperty("actualKwh").GetDecimal().Should().Be(20m);
        fleet.GetProperty("expectedKwh").GetDecimal().Should()
            .Be(Production.ExpectedKwh(8.4m, "TX", day.Month) + Production.ExpectedKwh(8.4m, "AZ", day.Month));
        var states = fleet.GetProperty("states").EnumerateArray().ToList();
        states.Select(s => s.GetProperty("state").GetString()).Should().Equal("AZ", "TX");
        states.Should().OnlyContain(s => s.GetProperty("counts").GetArrayLength() == 5
            && s.GetProperty("counts").EnumerateArray().Sum(c => c.GetProperty("count").GetInt32()) == 1);
        CountOf(states[0], "Offline").Should().Be(1);
    }

    [Fact]
    public async Task FR_P2_ASystemSwitchedOffToday_StillCountsForTheDayItRan()
    {
        // Arrange
        var (admin, running, _) = await SwitchedOnAsync();
        var (_, stopped, _) = await SwitchedOnAsync("2 Other St");
        foreach (var id in new[] { running, stopped })
            await ActiveSinceAsync(id, 10);
        await SwitchedOffAsync(stopped, DateTime.UtcNow);

        // Act
        var fleet = await FleetAsync(admin);

        // Assert - the fleet's day ended before it was switched off: it was there, and said nothing
        fleet.GetProperty("installations").GetInt32().Should().Be(2);
        fleet.GetProperty("worst").EnumerateArray().Select(w => w.GetProperty("installationId").GetInt32()).Should().Contain(stopped);
    }

    [Fact]
    public async Task FR_P5_TheFleetsDays_GiveEachDaysPace_AndAStormMovesThePaceNotTheCount()
    {
        // Arrange
        var (admin, _, clear, storm, pace) = await ClearDayThenStormAsync();

        // Act
        var trend = await OkJsonAsync(admin.GetAsync($"/api/production/fleet/days?from={Iso(clear)}&to={Iso(storm)}", Ct));

        // Assert - the pace falls from the table's to 30% (as written, each slot a whole Wh), and the same one system
        // needs a look on both days
        var days = trend.GetProperty("days").EnumerateArray().ToList();
        days.Select(DayOf).Should().Equal(clear, storm);
        days[0].GetProperty("fleetMedianRatio").GetDecimal().Should().BeApproximately(pace.Clear, 0.000001m);
        days[1].GetProperty("fleetMedianRatio").GetDecimal().Should().BeApproximately(pace.Storm, 0.000001m);
        pace.Storm.Should().BeApproximately(0.30m, 0.01m);
        days.Should().OnlyContain(d => d.GetProperty("needsALook").GetInt32() == 1
            && d.GetProperty("installations").GetInt32() == 11 && d.GetProperty("reporting").GetInt32() == 11);
    }

    [Fact]
    public async Task FR_P5_ASystemSwitchedOff_CountsOnlyForTheDaysItRan_AndNoDayStillRunningIsListed()
    {
        // Arrange - switched off two days ago, the other still running; asked for a week into the future too
        var (admin, running, _) = await SwitchedOnAsync();
        var (_, stopped, _) = await SwitchedOnAsync("2 Other St");
        foreach (var id in new[] { running, stopped })
            await ActiveSinceAsync(id, 10);
        var offAt = DateTime.UtcNow.AddDays(-2);
        await SwitchedOffAsync(stopped, offAt);
        var last = FleetDay();
        var from = last.AddDays(-4);
        // The running one reports every day, so the job works each date out; the stopped one says nothing
        for (var day = from; day <= last; day = day.AddDays(1))
            await GiveReadingsAsync(running, day, UsTimeZones.Central, 10m);

        // Act
        var trend = await OkJsonAsync(admin.GetAsync($"/api/production/fleet/days?from={Iso(from)}&to={Iso(last.AddDays(7))}", Ct));

        // Assert - two systems up to the day it was switched off, one after; nothing after the dashboard's day.
        // Too few report for a median (ADR 15), so the pace is null
        var off = LocalDays.LocalDateOf(offAt, UsTimeZones.Central);
        var days = trend.GetProperty("days").EnumerateArray().ToList();
        days.Select(DayOf).Should().Equal(Enumerable.Range(0, 5).Select(from.AddDays));
        days.Select(d => d.GetProperty("installations").GetInt32()).Should().Equal(days.Select(d => DayOf(d) <= off ? 2 : 1));
        days.Should().OnlyContain(d => d.GetProperty("fleetMedianRatio").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task FR_P5_ADatesNeedsALook_IsTheFleetDaysOwnCount()
    {
        // Arrange
        var (admin, _, _, storm, _) = await ClearDayThenStormAsync();

        // Act
        var fleet = await FleetAsync(admin);
        var trend = await OkJsonAsync(admin.GetAsync($"/api/production/fleet/days?from={Iso(storm)}&to={Iso(storm)}", Ct));

        // Assert - the trend's count for the date is the dashboard's systems below Excellent, Offline included
        var belowExcellent = new[] { "Good", "Warning", "Critical", "Offline" }.Sum(h => CountOf(fleet, h));
        trend.GetProperty("days").EnumerateArray().Single().GetProperty("needsALook").GetInt32()
            .Should().Be(belowExcellent).And.Be(fleet.GetProperty("worst").GetArrayLength());
    }

    [Fact]
    public async Task BR_P2_SwitchingOn_MarksItsFirstDate_ForTheFleetsRunningCount()
    {
        // Arrange and act - switched on now, before it has sent anything
        var (_, _, switchedOn) = await SwitchedOnAsync();
        switchedOn.EnsureSuccessStatusCode();

        // Assert - today's date where it stands is marked, in the switch-on's own transaction
        var today = LocalDays.LocalDateOf(DateTime.UtcNow, UsTimeZones.Central);
        (await Context.FleetDirtyDays.AsNoTracking().Select(d => d.Day).ToListAsync(Ct)).Should().Contain(today);
    }

    [Fact]
    public async Task FR_P5_ARangeThatIsntOne_Is400()
    {
        var admin = await CreateClientAsAsync(UserRole.Admin);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var responses = new[]
        {
            await admin.GetAsync($"/api/production/fleet/days?from={Iso(today)}", Ct),
            await admin.GetAsync($"/api/production/fleet/days?from={Iso(today)}&to={Iso(today.AddDays(-1))}", Ct),
            await admin.GetAsync($"/api/production/fleet/days?from={Iso(today.AddDays(-92))}&to={Iso(today)}", Ct),
            await admin.GetAsync($"/api/production/fleet/days?from=yesterday&to={Iso(today)}", Ct),
        };

        foreach (var bad in responses)
            await ShouldBeProblemAsync(bad, HttpStatusCode.BadRequest, "validation_failed");
    }

    [Fact]
    public async Task FR_P5_WithNoActiveInstallations_TheTrendIsEmpty()
    {
        var admin = await CreateClientAsAsync(UserRole.Admin);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var trend = await OkJsonAsync(admin.GetAsync($"/api/production/fleet/days?from={Iso(today.AddDays(-29))}&to={Iso(today)}", Ct));

        trend.GetProperty("days").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task AnInstallationThatIsntThere_Is404_AndANonsenseMonthOrYearIs400()
    {
        var (admin, id, _) = await SwitchedOnAsync();

        var unknown = await admin.GetAsync("/api/production/installations/9999/years/2026", Ct);
        var month13 = await admin.GetAsync($"/api/production/installations/{id}/years/2026/months/13", Ct);
        var month0 = await admin.GetAsync($"/api/production/installations/{id}/years/2026/months/0", Ct);
        var year1 = await admin.GetAsync($"/api/production/installations/{id}/years/1", Ct);

        await ShouldBeProblemAsync(unknown, HttpStatusCode.NotFound, "installation.not_found");
        foreach (var bad in new[] { month13, month0, year1 })
            await ShouldBeProblemAsync(bad, HttpStatusCode.BadRequest, "validation_failed");
    }

    [Fact]
    public async Task AnInstallationNotSwitchedOn_HasNoDays()
    {
        // Arrange - converted, never switched on
        var admin = await CreateClientAsAsync(UserRole.Admin);
        var id = await ConvertedAsync(admin);

        // Act
        var year = await OkJsonAsync(admin.GetAsync($"/api/production/installations/{id}/years/{DateTime.UtcNow.Year}", Ct));
        var month = await OkJsonAsync(admin.GetAsync($"/api/production/installations/{id}/years/{DateTime.UtcNow.Year}/months/{DateTime.UtcNow.Month}", Ct));

        // Assert
        year.GetProperty("actualKwh").GetDecimal().Should().Be(0m);
        year.GetProperty("expectedKwh").GetDecimal().Should().Be(0m);
        month.GetProperty("days").GetArrayLength().Should().Be(0);
    }
}
