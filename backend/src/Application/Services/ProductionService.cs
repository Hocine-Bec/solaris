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
// how it went (BR-P1, BR-P2, ADR 15), LocalDays and Installation.ProducingDays for which day is which (BR-P4).
//
// The views read the daily rollups (EnergyProduction), one row per installation and local day, and each date's fleet
// (FleetDay), both kept by RollupJob. A system's day is judged when read: its ratio against the median the job keeps
// for that date, so a system's month says what the fleet's page says about the same day. A date the job hasn't worked
// out yet has no median, and its systems are judged alone until it has (up to about a minute). A day without a rollup
// is a day the system said nothing: Offline, with nothing produced.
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

        // The day's rows, one read through the index on the day; a row added up from no readings means the same as none
        var made = (await production.GetFleetDaysAsync(day, day.AddDays(1)))
            .Where(r => r.ReadingCount > 0)
            .ToDictionary(r => r.InstallationId, r => Kwh(r.ActualWh));
        var median = (await production.GetFleetSummariesAsync(day, day.AddDays(1))).SingleOrDefault()?.MedianRatio;
        var systems = fleet
            .Where(i => i.WasProducingOn(day))
            .Select(i =>
            {
                var expected = Production.ExpectedKwh(i, day.Month);
                decimal? actual = made.TryGetValue(i.Id, out var kwh) ? kwh : null;
                return (Installation: i, ExpectedKwh: expected, ActualKwh: actual, Ratio: Production.RatioOf(actual, expected),
                    Health: Production.HealthOf(actual, expected, median));
            })
            .ToList();
        if (systems.Count == 0)
            return EmptyFleetDay(day);

        var worst = systems
            .Where(s => Production.NeedsALook(s.Health))
            .OrderBy(s => s.Ratio ?? -1m).ThenBy(s => s.Installation.Id)
            .Take(WorstShown)
            .Select(s => new WorstPerformerResponse(s.Installation.Id, AddressResponse.From(s.Installation.Address),
                s.Installation.Customer.FullName, s.ActualKwh ?? 0m, s.ExpectedKwh, s.Ratio, s.Health.ToString()))
            .ToList();
        var states = systems
            .GroupBy(s => s.Installation.Address.State)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new StateHealthResponse(g.Key, EveryHealthCounted(g.Select(s => s.Health))))
            .ToList();

        return new FleetDayResponse(day, systems.Count, systems.Count(s => s.ActualKwh is not null), median,
            systems.Sum(s => s.ActualKwh ?? 0m), systems.Sum(s => s.ExpectedKwh),
            EveryHealthCounted(systems.Select(s => s.Health)), states, worst);
    }

    public async Task<FleetDaysResponse> GetFleetDaysAsync(DateOnly from, DateOnly to)
    {
        var fleet = await installations.GetFleetAsync();
        // Never a day still running somewhere: the trend ends where the dashboard's day is
        if (LastDayEndedEverywhere(fleet) is not { } lastEnded || from > Min(to, lastEnded))
            return new FleetDaysResponse([]);

        // The dates the job has worked out; a date with no row at all (no system reported) isn't listed
        var days = await production.GetFleetSummariesAsync(from, Min(to, lastEnded).AddDays(1));
        return new FleetDaysResponse(days
            .Select(d => new FleetDaySummaryResponse(d.Day, d.Running, d.Reporting, d.MedianRatio, d.NeedsALook))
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

    /// <summary>
    /// One system's days between two dates, both included: only the days it was producing, and only those that have
    /// ended where it stands (BR-P4), so a day under way, or still to come, is never read as a day that made nothing.
    /// Its own rows, by the key, each judged against that date's median (ADR 15).
    /// </summary>
    private async Task<IReadOnlyList<DayProductionResponse>> SystemDaysAsync(Installation installation, DateOnly from, DateOnly to)
    {
        if (installation.ProducingDays() is not { } producing)
            return [];
        var start = Max(from, producing.From);
        var end = Min(Min(to, LocalDays.LastDayEnded(installation.TimeZone, Now())), producing.Until ?? to);
        if (start > end)
            return [];

        var made = (await production.GetDaysAsync(installation.Id, start, end.AddDays(1)))
            .Where(r => r.ReadingCount > 0)
            .ToDictionary(r => r.Day, r => Kwh(r.ActualWh));
        var medians = (await production.GetFleetSummariesAsync(start, end.AddDays(1)))
            .ToDictionary(d => d.Day, d => d.MedianRatio);

        var days = new List<DayProductionResponse>();
        for (var day = start; day <= end; day = day.AddDays(1))
        {
            var expected = Production.ExpectedKwh(installation, day.Month);
            decimal? actual = made.TryGetValue(day, out var kwh) ? kwh : null;
            var health = Production.HealthOf(actual, expected, medians.GetValueOrDefault(day));
            days.Add(new DayProductionResponse(day, actual ?? 0m, expected, actual is not null, health.ToString()));
        }
        return days;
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

    private static FleetDayResponse EmptyFleetDay(DateOnly day) =>
        new(day, 0, 0, null, 0m, 0m, EveryHealthCounted([]), [], []);

    /// <summary>Watt-hours as the kilowatt-hours the views report.</summary>
    private static decimal Kwh(long wh) => wh / (decimal)EnergyReading.WhPerKwh;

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
