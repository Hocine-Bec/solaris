using Application.Common.Models;
using Application.DTOs.Common;
using Application.DTOs.Production;
using Application.Errors;
using Application.Interfaces.Repositories;
using Application.Interfaces.Services;
using Domain.Common;
using Domain.Entities;
using Domain.Enums;

namespace Application.Services;

// What the systems produced (FR-P2 to FR-P5). The rules are the Domain's: Production for what a day should make and
// how it went (BR-P1, BR-P2, ADR 15), LocalDays for which day is which (BR-P4).
//
// The views read the daily rollups (EnergyProduction), one row per installation and local day, which RollupJob adds
// up from the readings. A rollup holds only what the readings say: what a day should have made comes from the
// system's design, and how it went from the fleet's day, both worked out here. A day without a row is a day the
// system said nothing: Offline, with nothing produced.
//
// Every view judges a day the same way (JudgeAsync): the systems running that day, Active or switched off since, each
// against the middle of that day's ratios. So a system's month says what the fleet's page said about the same day.
public class ProductionService(
    IEnergyProductionRepo production,
    IInstallationRepo installations,
    TimeProvider time) : IProductionService
{
    /// <summary>How many of the worst performers the dashboard names (FR-P2).</summary>
    private const int WorstShown = 20;

    public async Task<FleetDayResponse> GetFleetDayAsync()
    {
        var fleet = await installations.GetFleetAsync();
        if (LastDayEndedEverywhere(fleet) is not { } day)
            return EmptyFleetDay(DateOnly.FromDateTime(Now()));

        var judged = (await JudgeAsync(fleet, day, day)).Single();
        if (judged.Systems.Count == 0)
            return EmptyFleetDay(day);

        var worst = judged.Systems
            .Where(s => Production.NeedsALook(s.Health))
            .OrderBy(s => s.Ratio ?? -1m).ThenBy(s => s.Installation.Id)
            .Take(WorstShown)
            .Select(s => new WorstPerformerResponse(s.Installation.Id, AddressResponse.From(s.Installation.Address),
                s.Installation.Customer.FullName, s.ActualKwh ?? 0m, s.ExpectedKwh, s.Ratio, s.Health.ToString()))
            .ToList();
        var states = judged.Systems
            .GroupBy(s => s.Installation.Address.State)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new StateHealthResponse(g.Key, EveryHealthCounted(g.Select(s => s.Health))))
            .ToList();

        return new FleetDayResponse(day, judged.Systems.Count, judged.Reporting, judged.FleetMedianRatio,
            judged.Systems.Sum(s => s.ActualKwh ?? 0m), judged.Systems.Sum(s => s.ExpectedKwh),
            EveryHealthCounted(judged.Systems.Select(s => s.Health)), states, worst);
    }

    public async Task<FleetDaysResponse> GetFleetDaysAsync(DateOnly from, DateOnly to)
    {
        var fleet = await installations.GetFleetAsync();
        // Never a day still running somewhere: the trend ends where the dashboard's day is
        if (LastDayEndedEverywhere(fleet) is not { } lastEnded || from > Min(to, lastEnded))
            return new FleetDaysResponse([]);

        var days = await JudgeAsync(fleet, from, Min(to, lastEnded));
        return new FleetDaysResponse(days
            .Select(d => new FleetDaySummaryResponse(d.Day, d.Systems.Count, d.Reporting, d.FleetMedianRatio,
                d.Systems.Count(s => Production.NeedsALook(s.Health))))
            .ToList());
    }

    public async Task<Result<MonthProductionResponse>> GetMonthAsync(int installationId, int year, int month)
    {
        if (await installations.GetWithAddressAsync(installationId) is not { } installation)
            return Result.Failure<MonthProductionResponse>(InstallationErrors.NotFound(installationId));

        var first = new DateOnly(year, month, 1);
        var days = await SystemDaysAsync(installation, first, first.AddMonths(1).AddDays(-1));
        return Result.Success(new MonthProductionResponse(installationId, year, month,
            days.Sum(d => d.ActualKwh), days.Sum(d => d.ExpectedKwh), days));
    }

    public async Task<Result<YearProductionResponse>> GetYearAsync(int installationId, int year)
    {
        if (await installations.GetWithAddressAsync(installationId) is not { } installation)
            return Result.Failure<YearProductionResponse>(InstallationErrors.NotFound(installationId));

        var days = await SystemDaysAsync(installation, new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var months = Enumerable.Range(1, 12).Select(month =>
        {
            var its = days.Where(d => d.Day.Month == month).ToList();
            return new MonthProductionTotalResponse(month, its.Sum(d => d.ActualKwh), its.Sum(d => d.ExpectedKwh));
        }).ToList();

        return Result.Success(new YearProductionResponse(installationId, year,
            months.Sum(m => m.ActualKwh), months.Sum(m => m.ExpectedKwh), months, days));
    }

    // ----

    /// <summary>One system on one day, judged (BR-P2): <see cref="ActualKwh"/> is null when it sent nothing.</summary>
    private sealed record JudgedSystem(Installation Installation, decimal ExpectedKwh, decimal? ActualKwh, decimal? Ratio, ProductionHealth Health);

    /// <summary>One day of the fleet: the systems running that day, and the middle ratio they were measured against.</summary>
    private sealed record JudgedDay(DateOnly Day, decimal? FleetMedianRatio, IReadOnlyList<JudgedSystem> Systems)
    {
        public int Reporting => Systems.Count(s => s.ActualKwh is not null);
    }

    /// <summary>The local days a system was producing: from its switch-on, to its switch-off if it has one.</summary>
    private sealed record Running(Installation Installation, DateOnly From, DateOnly? To)
    {
        public bool On(DateOnly day) => day >= From && (To is not { } to || day <= to);
    }

    /// <summary>
    /// Each day from <paramref name="from"/> to <paramref name="to"/>, both included, judged as the dashboard judges
    /// it: every system running that day, each against the middle of the day's ratios (ADR 15). One read of the
    /// rollups for the whole range.
    /// </summary>
    private async Task<IReadOnlyList<JudgedDay>> JudgeAsync(IReadOnlyList<Installation> fleet, DateOnly from, DateOnly to)
    {
        // A row added up from no readings at all means the same as no row
        var actual = (await production.GetFleetDaysAsync(from, to.AddDays(1)))
            .Where(r => r.ReadingCount > 0)
            .ToDictionary(r => (r.InstallationId, r.Day), r => Kwh(r.ActualWh));
        var running = fleet.Select(RunningOf).OfType<Running>().ToList();

        var days = new List<JudgedDay>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var measured = running.Where(r => r.On(day)).Select(r =>
            {
                var expected = ExpectedFor(r.Installation, day.Month);
                decimal? kwh = actual.TryGetValue((r.Installation.Id, day), out var made) ? made : null;
                return (r.Installation, Expected: expected, Actual: kwh, Ratio: RatioOf(kwh, expected));
            }).ToList();

            // Health is measured against the middle of the day's ratios, so the weather moves everyone together
            var median = Production.FleetMedianRatio(measured.Where(m => m.Ratio is not null).Select(m => m.Ratio!.Value).ToList());
            days.Add(new JudgedDay(day, median, measured
                .Select(m => new JudgedSystem(m.Installation, m.Expected, m.Actual, m.Ratio, Production.HealthOf(m.Actual, m.Expected, median)))
                .ToList()));
        }
        return days;
    }

    /// <summary>
    /// One system's days between two dates, both included, each judged against its fleet: only the days it was
    /// running, and only those that have ended where it stands (BR-P4), so a day under way, or still to come, is never
    /// read as a day that made nothing.
    /// </summary>
    private async Task<IReadOnlyList<DayProductionResponse>> SystemDaysAsync(Installation installation, DateOnly from, DateOnly to)
    {
        if (RunningOf(installation) is not { } running)
            return [];
        var start = Max(from, running.From);
        var end = Min(Min(to, LocalDays.LastDayEnded(installation.TimeZone, Now())), running.To ?? to);
        if (start > end)
            return [];

        var days = await JudgeAsync(await installations.GetFleetAsync(), start, end);
        return days
            .Select(d => d.Systems.Single(s => s.Installation.Id == installation.Id))
            .Zip(days, (s, d) => new DayProductionResponse(d.Day, s.ActualKwh ?? 0m, s.ExpectedKwh, s.ActualKwh is not null, s.Health.ToString()))
            .ToList();
    }

    /// <summary>
    /// The last local day that has ended in every zone where a system is Active (FR-P2); null when none is. A system
    /// switched off doesn't hold the day back: it no longer produces anything.
    /// </summary>
    private DateOnly? LastDayEndedEverywhere(IReadOnlyList<Installation> fleet)
    {
        var zones = fleet.Where(i => i.Status == InstallationStatus.Active).Select(i => i.TimeZone).Distinct().ToList();
        return zones.Count == 0 ? null : LocalDays.LastDayEndedEverywhere(zones, Now());
    }

    /// <summary>
    /// The local days the system was switched on for, in its own zone; null if it never was. Switched on during a
    /// day, it counts from that day; switched off during one, up to and including it.
    /// </summary>
    private static Running? RunningOf(Installation installation)
    {
        if (installation.ActivatedAt is not { } activatedAt)
            return null;
        var zone = installation.TimeZone;
        DateOnly? until = installation.Status == InstallationStatus.Deactivated
            ? LocalDays.LocalDateOf(installation.StatusChangedAt, zone)
            : null;
        return new Running(installation, LocalDays.LocalDateOf(activatedAt, zone), until);
    }

    private static FleetDayResponse EmptyFleetDay(DateOnly day) =>
        new(day, 0, 0, null, 0m, 0m, EveryHealthCounted([]), [], []);

    private static decimal ExpectedFor(Installation installation, int month) =>
        installation.SystemSizeKw is { } size ? Production.ExpectedKwh(size, installation.Address.State, month) : 0m;

    /// <summary>Watt-hours as the kilowatt-hours the views report.</summary>
    private static decimal Kwh(long wh) => wh / (decimal)EnergyReading.WhPerKwh;

    private static decimal? RatioOf(decimal? actual, decimal expected) =>
        actual is { } kwh && expected > 0 ? kwh / expected : null;

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    /// <summary>Every health with its count, worst last, so a screen can draw them all without inventing zeroes.</summary>
    private static IReadOnlyList<HealthCountResponse> EveryHealthCounted(IEnumerable<ProductionHealth> healths)
    {
        var counted = healths.GroupBy(h => h).ToDictionary(g => g.Key, g => g.Count());
        return Enum.GetValues<ProductionHealth>()
            .Select(health => new HealthCountResponse(health.ToString(), counted.GetValueOrDefault(health)))
            .ToList();
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;
}
