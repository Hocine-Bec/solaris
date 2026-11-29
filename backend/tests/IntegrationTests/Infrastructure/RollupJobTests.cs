using Domain.Common;
using Domain.Entities;
using Domain.Enums;
using FluentAssertions;
using Infrastructure.Migrations;
using Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.Extensions.Logging.Abstractions;
using TestUtilities.Base;
using TestUtilities.Database;
using TestUtilities.Factories;

namespace IntegrationTests.Infrastructure;

// RollupJob on PostgreSQL (BR-P3, BR-P4): the marked days added up from their readings, over each installation's own
// local hours, as often as asked and by as many runs at once as there are; then, one level up, each date's fleet
// worked out again from the dates those days marked (ADR 15, ADR 17).
public class RollupJobTests(PostgresFixture database) : IntegrationTestBase(database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private int _seeded;

    private RollupJob Job(int batchSize = 1000) => new(CreateContext(), NullLogger<RollupJob>.Instance) { BatchSize = batchSize };

    private async Task<int> AnInstallationAsync(string timeZone = UsTimeZones.Central, string? state = null)
    {
        var address = AddressFactory.CreateFakeAddress(id: 0, street: $"{_seeded + 1} Rollup Rd", state: state);
        await SeedAsync(address);
        var customer = new Customer
        {
            FirstName = "Grace", LastName = "Kim", Email = $"rollup{_seeded}@example.com",
            NormalizedEmail = $"ROLLUP{_seeded}@EXAMPLE.COM", PhoneNumber = "(512) 555-0110",
            ContactAddressId = address.Id, Status = CustomerStatus.Active, RegistrationDate = DateTime.UtcNow
        };
        await SeedAsync(customer);
        var lead = LeadFactory.CreateFakeLead(id: 0, addressId: address.Id, status: LeadStatus.Converted);
        await SeedAsync(lead);
        var installation = new Installation
        {
            CustomerId = customer.Id, AddressId = address.Id, LeadId = lead.Id, Status = InstallationStatus.Active,
            TimeZone = timeZone, SystemSizeKw = 8.4m, PanelCount = 21, InverterType = "Enphase IQ8M",
            CreatedAt = DateTime.UtcNow, StatusChangedAt = DateTime.UtcNow, ActivatedAt = DateTime.UtcNow.AddDays(-60)
        };
        await SeedAsync(installation);
        _seeded++;
        return installation.Id;
    }

    /// <summary>A reading at a moment, and its local day marked, as the ingestion's one statement does both.</summary>
    private async Task ReadAsync(int installationId, DateTime slotStart, int wh, string timeZone = UsTimeZones.Central)
    {
        await Context.Database.ExecuteSqlAsync($"""
            INSERT INTO energy_readings (installation_id, slot_start, energy_wh) VALUES ({installationId}, {slotStart}, {wh});
            INSERT INTO production_dirty_days (installation_id, day)
            VALUES ({installationId}, {LocalDays.LocalDateOf(slotStart, timeZone)}) ON CONFLICT DO NOTHING;
            """, Ct);
    }

    /// <summary>A day ten days back, at noon where the systems stand: they were switched on 60 days ago.</summary>
    private static readonly DateOnly D = LocalDays.LocalDateOf(DateTime.UtcNow.AddDays(-10), UsTimeZones.Central);

    private static DateTime NoonOn(DateOnly day) => LocalDays.WindowUtc(day, UsTimeZones.Central).FromUtc.AddHours(12);

    /// <summary>
    /// Eleven systems, enough for a median (ADR 15), the k-th making k kWh on <see cref="D"/>; all in Texas, so all
    /// should make the same and the sixth is the middle one.
    /// </summary>
    private async Task<List<int>> ElevenSystemsOnDAsync()
    {
        var ids = new List<int>();
        for (var k = 1; k <= 11; k++)
        {
            var id = await AnInstallationAsync(state: "TX");
            await ReadAsync(id, NoonOn(D), k * 1000);
            ids.Add(id);
        }
        return ids;
    }

    private async Task<FleetDay?> FleetDayAsync(DateOnly day) =>
        await CreateContext().FleetDays.AsNoTracking().SingleOrDefaultAsync(d => d.Day == day, Ct);

    /// <summary>What the date should hold, worked out here from its rollups with the Domain's rules.</summary>
    private async Task<FleetDaySummary> ExpectedFleetDayAsync(DateOnly day)
    {
        var context = CreateContext();
        var made = await context.EnergyProduction.AsNoTracking().Where(p => p.Day == day && p.ReadingCount > 0)
            .ToDictionaryAsync(p => p.InstallationId, p => p.ActualWh / (decimal)EnergyReading.WhPerKwh, Ct);
        var fleet = await context.Installations.AsNoTracking().Include(i => i.Address).ToListAsync(Ct);
        return Production.SummarizeFleetDay(fleet.Where(i => i.WasProducingOn(day))
            .Select(i => (made.TryGetValue(i.Id, out var kwh) ? kwh : (decimal?)null, Production.ExpectedKwh(i, day.Month)))
            .ToList());
    }

    private async Task<EnergyProduction?> DayAsync(int installationId, DateOnly day) =>
        await CreateContext().EnergyProduction.AsNoTracking()
            .SingleOrDefaultAsync(p => p.InstallationId == installationId && p.Day == day, Ct);

    [Fact]
    public async Task AMarkedDay_IsAddedUpFromItsReadings_AndItsMarkCleared()
    {
        // Arrange - three readings on 20 November, Central
        var id = await AnInstallationAsync();
        var (from, _) = LocalDays.WindowUtc(new DateOnly(2026, 11, 20), UsTimeZones.Central);
        foreach (var (hour, wh) in new[] { (9, 1000), (12, 2500), (15, 800) })
            await ReadAsync(id, from.AddHours(hour), wh);

        // Act
        var result = await Job().RunAsync(Ct);

        // Assert
        result.Days.Should().Be(1);
        var day = await DayAsync(id, new DateOnly(2026, 11, 20));
        (day!.ActualWh, day.ReadingCount).Should().Be((4300, 3));
        (await Context.ProductionDirtyDays.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task BR_P3_ADayAddedUpTwice_IsTheSameRow()
    {
        // Arrange
        var id = await AnInstallationAsync();
        var (from, _) = LocalDays.WindowUtc(new DateOnly(2026, 11, 20), UsTimeZones.Central);
        await ReadAsync(id, from.AddHours(12), 2500);
        await Job().RunAsync(Ct);
        var first = await DayAsync(id, new DateOnly(2026, 11, 20));

        // Act - the same day marked again with nothing new, and added up again
        await Context.Database.ExecuteSqlAsync(
            $"INSERT INTO production_dirty_days (installation_id, day) VALUES ({id}, {new DateOnly(2026, 11, 20)})", Ct);
        await Job().RunAsync(Ct);

        // Assert
        var again = await DayAsync(id, new DateOnly(2026, 11, 20));
        (again!.ActualWh, again.ReadingCount).Should().Be((first!.ActualWh, first.ReadingCount));
        (await Context.EnergyProduction.CountAsync(Ct)).Should().Be(1);
    }

    [Fact]
    public async Task BR_P3_ALateReading_ChangesOnlyItsOwnDay()
    {
        // Arrange - two days already added up
        var id = await AnInstallationAsync();
        var (the20th, _) = LocalDays.WindowUtc(new DateOnly(2026, 11, 20), UsTimeZones.Central);
        var (the21st, _) = LocalDays.WindowUtc(new DateOnly(2026, 11, 21), UsTimeZones.Central);
        await ReadAsync(id, the20th.AddHours(12), 2500);
        await ReadAsync(id, the21st.AddHours(12), 3000);
        await Job().RunAsync(Ct);

        // Act - a reading for the 20th arrives days later
        await ReadAsync(id, the20th.AddHours(13), 1000);
        var result = await Job().RunAsync(Ct);

        // Assert - only the 20th was added up again, and now holds it
        result.Days.Should().Be(1);
        (await DayAsync(id, new DateOnly(2026, 11, 20)))!.ActualWh.Should().Be(3500);
        (await DayAsync(id, new DateOnly(2026, 11, 21)))!.ActualWh.Should().Be(3000);
    }

    [Fact]
    public async Task BR_P4_AReadingBelongsToTheLocalDay_NotTheUtcOne()
    {
        // Arrange - 05:30 UTC on 21 November is still the 20th in Chicago (UTC-6)
        var id = await AnInstallationAsync();
        await ReadAsync(id, new DateTime(2026, 11, 21, 5, 30, 0, DateTimeKind.Utc), 700);
        await ReadAsync(id, new DateTime(2026, 11, 21, 6, 0, 0, DateTimeKind.Utc), 900);

        // Act
        await Job().RunAsync(Ct);

        // Assert
        (await DayAsync(id, new DateOnly(2026, 11, 20)))!.ActualWh.Should().Be(700);
        (await DayAsync(id, new DateOnly(2026, 11, 21)))!.ActualWh.Should().Be(900);
    }

    [Theory]
    [InlineData(2026, 3, 8, 92)]     // the clocks go forward: 23 hours
    [InlineData(2026, 11, 1, 100)]   // the clocks go back: 25 hours
    [InlineData(2026, 6, 15, 96)]
    public async Task BR_P4_ADaylightSavingDay_IsAllOfItsSlots(int year, int month, int dayOfMonth, int slots)
    {
        // Arrange - a reading in every slot of the local day, and one either side of it
        var id = await AnInstallationAsync();
        var day = new DateOnly(year, month, dayOfMonth);
        var (from, to) = LocalDays.WindowUtc(day, UsTimeZones.Central);
        for (var at = from; at < to; at = at.AddMinutes(15))
            await ReadAsync(id, at, 10);
        await ReadAsync(id, from.AddMinutes(-15), 10);
        await ReadAsync(id, to, 10);

        // Act
        await Job().RunAsync(Ct);

        // Assert
        (await DayAsync(id, day))!.ReadingCount.Should().Be(slots);
    }

    [Fact]
    public async Task BR_P4_ArizonasDay_IsAlwaysNinetySixSlots()
    {
        // Arrange - the day Chicago's clocks go back; Arizona's don't move
        var id = await AnInstallationAsync(UsTimeZones.Arizona);
        var day = new DateOnly(2026, 11, 1);
        var (from, to) = LocalDays.WindowUtc(day, UsTimeZones.Arizona);
        for (var at = from; at < to; at = at.AddMinutes(15))
            await ReadAsync(id, at, 10, UsTimeZones.Arizona);

        // Act
        await Job().RunAsync(Ct);

        // Assert
        (await DayAsync(id, day))!.ReadingCount.Should().Be(96);
    }

    [Fact]
    public async Task BR_P4_TwoZones_AddUpTheSameDateOverTheirOwnHours()
    {
        // Arrange - one moment, 07:00 UTC on 21 November: the 21st in New York, still the 20th in Hawaii
        var eastern = await AnInstallationAsync(UsTimeZones.Eastern);
        var hawaii = await AnInstallationAsync(UsTimeZones.Hawaii);
        var moment = new DateTime(2026, 11, 21, 7, 0, 0, DateTimeKind.Utc);
        await ReadAsync(eastern, moment, 500, UsTimeZones.Eastern);
        await ReadAsync(hawaii, moment, 600, UsTimeZones.Hawaii);

        // Act
        await Job().RunAsync(Ct);

        // Assert
        (await DayAsync(eastern, new DateOnly(2026, 11, 21)))!.ActualWh.Should().Be(500);
        (await DayAsync(hawaii, new DateOnly(2026, 11, 20)))!.ActualWh.Should().Be(600);
    }

    [Fact]
    public async Task MoreMarkedDaysThanABatch_AreAllAddedUp_InSeveralBatches()
    {
        // Arrange - 25 days, with batches of 10
        var id = await AnInstallationAsync();
        for (var n = 0; n < 25; n++)
        {
            var (from, _) = LocalDays.WindowUtc(new DateOnly(2026, 10, 1).AddDays(n), UsTimeZones.Central);
            await ReadAsync(id, from.AddHours(12), 100 + n);
        }

        // Act
        var result = await Job(batchSize: 10).RunAsync(Ct);

        // Assert
        (result.Batches, result.Days).Should().Be((3, 25));
        (await Context.EnergyProduction.CountAsync(Ct)).Should().Be(25);
        (await Context.ProductionDirtyDays.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task TwoRunsAtOnce_NeverTakeTheSameDay()
    {
        // Arrange - 200 marked days, and two jobs released together with small batches, so they overlap
        var id = await AnInstallationAsync();
        for (var n = 0; n < 200; n++)
        {
            var (from, _) = LocalDays.WindowUtc(new DateOnly(2026, 5, 1).AddDays(n), UsTimeZones.Central);
            await ReadAsync(id, from.AddHours(12), 100);
        }
        using var start = new SemaphoreSlim(0);
        var runs = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            await start.WaitAsync(Ct);
            return await Job(batchSize: 10).RunAsync(Ct);
        }, Ct)).ToList();

        // Act
        start.Release(2);
        var results = await Task.WhenAll(runs);

        // Assert - between them every day once: SKIP LOCKED let each take what the other hadn't
        results.Sum(r => r.Days).Should().Be(200);
        (await Context.EnergyProduction.CountAsync(Ct)).Should().Be(200);
    }

    [Fact]
    public async Task ADayAddedUp_MarksItsDate_AndTheSecondStepWorksOutTheFleet()
    {
        // Arrange
        await ElevenSystemsOnDAsync();

        // Act
        var result = await Job().RunAsync(Ct);

        // Assert - the date holds what the Domain's rules give from its rollups, and nothing is left marked
        result.FleetDays.Should().Be(1);
        var date = await FleetDayAsync(D);
        var expected = await ExpectedFleetDayAsync(D);
        (date!.MedianRatio, date.Reporting, date.Running, date.NeedsALook)
            .Should().Be((expected.MedianRatio, 11, 11, expected.NeedsALook));
        (await CreateContext().FleetDirtyDays.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task ADateClaimedWhileALateReadingArrives_IsWorkedOutAgain_NeverLeftStale()
    {
        // Arrange - the date worked out once; then marked again, and a run's claim on it held open on connection 1,
        // with a stale row written and not committed
        var ids = await ElevenSystemsOnDAsync();
        await Job().RunAsync(Ct);
        var before = (await FleetDayAsync(D))!.MedianRatio;
        await Context.Database.ExecuteSqlAsync($"INSERT INTO fleet_dirty_days (day) VALUES ({D})", Ct);
        await using var holder = CreateContext();
        await using var held = await holder.Database.BeginTransactionAsync(Ct);
        var claimed = await holder.Database.SqlQueryRaw<DateOnly>(RollupJob.ClaimFleetDatesSql, new NpgsqlParameter("limit", 50))
            .ToListAsync(Ct);
        claimed.Should().Equal(D);
        await holder.Database.ExecuteSqlAsync($"UPDATE fleet_days SET median_ratio = 0.123 WHERE day = {D}", Ct);

        // Act - a late reading for the middle system (6 kWh to 9), and the job's step 1 for it on connection 2: its mark
        // of the date must wait for connection 1's claim. PostgreSQL shows only a statement's first 1,024 characters,
        // so step 1 is found by its start
        await ReadAsync(ids[5], NoonOn(D).AddHours(1), 3000);
        var run = Job().RunAsync(Ct);
        var waiting = false;
        for (var n = 0; n < 100 && !waiting; n++)
        {
            await Task.Delay(50, Ct);
            waiting = await Context.Database.SqlQuery<int>($"""
                SELECT count(*)::int AS "Value" FROM pg_stat_activity
                WHERE datname = current_database() AND wait_event_type = 'Lock' AND wait_event = 'transactionid'
                  AND query LIKE '%DELETE FROM production_dirty_days%'
                """).SingleAsync(Ct) > 0;
        }
        waiting.Should().BeTrue("step 1's mark waits for the claim held on the date");
        run.IsCompleted.Should().BeFalse();
        await held.CommitAsync(Ct);
        await run;
        await Job().RunAsync(Ct);

        // Assert - the date's median has the late reading in it, and the date isn't marked any more
        var after = await FleetDayAsync(D);
        after!.MedianRatio.Should().Be((await ExpectedFleetDayAsync(D)).MedianRatio).And.NotBe(before).And.NotBe(0.123m);
        (await CreateContext().FleetDirtyDays.AnyAsync(d => d.Day == D, Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task TwoRunsAtOnce_MarkingTheSameDatesInOppositeOrders_NeverDeadlock()
    {
        // Arrange - two systems with the same 300 dates, one's days queued forwards and the other's backwards; each run
        // claims one system's whole queue (batches of 300), so the two hold the same dates and write their marks at once
        var forwards = await AnInstallationAsync();
        var backwards = await AnInstallationAsync();
        var dates = Enumerable.Range(0, 300).Select(n => D.AddDays(-n)).ToList();
        foreach (var date in dates)
            await Context.Database.ExecuteSqlAsync(
                $"INSERT INTO energy_readings (installation_id, slot_start, energy_wh) VALUES ({forwards}, {NoonOn(date)}, 100), ({backwards}, {NoonOn(date)}, 200)", Ct);

        for (var round = 0; round < 5; round++)
        {
            foreach (var (id, order) in new[] { (forwards, dates), (backwards, Enumerable.Reverse(dates).ToList()) })
                foreach (var date in order)
                    await Context.Database.ExecuteSqlAsync(
                        $"INSERT INTO production_dirty_days (installation_id, day) VALUES ({id}, {date}) ON CONFLICT DO NOTHING", Ct);
            using var start = new SemaphoreSlim(0);
            var runs = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
            {
                await start.WaitAsync(Ct);
                return await Job(batchSize: 300).RunAsync(Ct);
            }, Ct)).ToList();

            // Act
            start.Release(2);
            var results = await Task.WhenAll(runs);

            // Assert - no deadlock (it would have thrown), every day added up once
            results.Sum(r => r.Days).Should().Be(600);
        }
        (await CreateContext().FleetDays.CountAsync(Ct)).Should().Be(300);
        (await CreateContext().FleetDirtyDays.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task TheMigrationsBackfill_MarksEveryDateWithRollups_AndTheJobWorksThemOut()
    {
        // Arrange - rollups for three dates, two systems, one date shared, as an existing database holds them
        var a = await AnInstallationAsync();
        var b = await AnInstallationAsync();
        foreach (var (id, date) in new[] { (a, D), (a, D.AddDays(-1)), (b, D), (b, D.AddDays(-2)) })
            await Context.Database.ExecuteSqlAsync($"""
                INSERT INTO energy_production (installation_id, day, actual_wh, reading_count, computed_at)
                VALUES ({id}, {date}, 5000, 40, now())
                """, Ct);

        // Act
        await Context.Database.ExecuteSqlRawAsync(AddFleetDays.MarkEveryDateSql, Ct);
        var marked = await CreateContext().FleetDirtyDays.Select(d => d.Day).OrderBy(d => d).ToListAsync(Ct);
        await Job().RunAsync(Ct);

        // Assert - each date marked once, then each worked out
        marked.Should().Equal(D.AddDays(-2), D.AddDays(-1), D);
        (await CreateContext().FleetDays.Select(d => d.Day).OrderBy(d => d).ToListAsync(Ct)).Should().Equal(marked);
    }

    [Fact]
    public async Task NothingMarked_IsNothingToDo()
    {
        var result = await Job().RunAsync(Ct);

        (result.Batches, result.Days).Should().Be((0, 0));
    }
}
