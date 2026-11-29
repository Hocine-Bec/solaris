using Application.DTOs.Common;

namespace Application.DTOs.Production;

/// <summary>
/// The fleet's last finished day (FR-P2): what it made against what it should have, how many systems are at each
/// health, where they stand, and the ones doing worst. The day is the last one that has ended in every zone the fleet
/// stands in, so nothing is counted while it is still running. <see cref="FleetMedianRatio"/> is what health was
/// measured against (ADR 15); null when too few systems reported that day, and each system was then judged against
/// its own expected production alone. <see cref="ExpectedKwh"/> counts every system that was running, Offline ones
/// too, which add nothing to <see cref="ActualKwh"/>.
/// </summary>
public sealed record FleetDayResponse(
    DateOnly Day,
    int Installations,
    int Reporting,
    decimal? FleetMedianRatio,
    decimal ActualKwh,
    decimal ExpectedKwh,
    IReadOnlyList<HealthCountResponse> Counts,
    IReadOnlyList<StateHealthResponse> States,
    IReadOnlyList<WorstPerformerResponse> Worst);

public sealed record HealthCountResponse(string Health, int Count);

/// <summary>One state's systems at each health that day, every health listed; only states with a system appear.</summary>
public sealed record StateHealthResponse(string State, IReadOnlyList<HealthCountResponse> Counts);

/// <summary>One of the systems doing worst, lowest first: what it made against what it should have.</summary>
public sealed record WorstPerformerResponse(
    int InstallationId,
    AddressResponse Address,
    string CustomerName,
    decimal ActualKwh,
    decimal ExpectedKwh,
    decimal? Ratio,
    string Health);

/// <summary>The fleet's finished days in a range (FR-P5), oldest first: a trend, one row a day.</summary>
public sealed record FleetDaysResponse(IReadOnlyList<FleetDaySummaryResponse> Days);

/// <summary>
/// One of the fleet's days: how many systems were running and how many reported, the day's middle ratio (ADR 15; null
/// below ten reporting) and how many systems needed a look (any health but Excellent, as in the worst list).
/// </summary>
public sealed record FleetDaySummaryResponse(
    DateOnly Day,
    int Installations,
    int Reporting,
    decimal? FleetMedianRatio,
    int NeedsALook);

/// <summary>
/// One installation's month, day by day (FR-P3), in its own local days (BR-P4): only the days that have ended there,
/// and the totals of those.
/// </summary>
public sealed record MonthProductionResponse(
    int InstallationId,
    int Year,
    int Month,
    decimal ActualKwh,
    decimal ExpectedKwh,
    IReadOnlyList<DayProductionResponse> Days);

/// <summary>
/// One local day of one installation. <see cref="Reported"/> is false when it sent no readings at all that day, which
/// is also what makes its <see cref="Health"/> Offline; otherwise the health is judged against the fleet's day (BR-P2).
/// </summary>
public sealed record DayProductionResponse(DateOnly Day, decimal ActualKwh, decimal ExpectedKwh, bool Reported, string Health);

/// <summary>One installation's year (FR-P4): every month's totals, and the days that have ended, as in a month.</summary>
public sealed record YearProductionResponse(
    int InstallationId,
    int Year,
    decimal ActualKwh,
    decimal ExpectedKwh,
    IReadOnlyList<MonthProductionTotalResponse> Months,
    IReadOnlyList<DayProductionResponse> Days);

public sealed record MonthProductionTotalResponse(int Month, decimal ActualKwh, decimal ExpectedKwh);
