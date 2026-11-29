using Domain.Entities;
using Domain.Enums;

namespace Domain.Common;

/// <summary>
/// What a day should have produced and how the day went (BR-P1, BR-P2).
///
/// A day's ratio is what the system made divided by what a system its size should make in that month where it
/// stands. Health is that ratio against <b>the fleet's</b> for the same day, not against the table alone: the
/// weather moves every system together, so a cloudy week would otherwise read as a fleet of broken systems
/// (ADR 15). When too few systems reported that day for a median to mean anything, the ratio stands on its own.
/// </summary>
public static class Production
{
    /// <summary>Of what a perfect system would make, what a real one does: wiring, inverter, dust, heat (BR-P1).</summary>
    public const decimal PerformanceRatio = 0.80m;

    /// <summary>Below this many systems reporting, a day's median says more about the few than about the weather.</summary>
    public const int SmallestFleet = 10;

    /// <summary>What a system of this size should make on a day of this month, where it stands (BR-P1).</summary>
    public static decimal ExpectedKwh(decimal systemSizeKw, string state, int month) =>
        systemSizeKw * PeakSunHours.For(state, month) * PerformanceRatio;

    /// <summary>
    /// The middle of the day's ratios, which the fleet's weather moves: the average of the two middle ones when
    /// there is an even number. Null when too few systems reported, and the day is then judged against the table
    /// alone. Only systems that reported count: a silent one is Offline, and would otherwise drag the middle down.
    /// </summary>
    public static decimal? FleetMedianRatio(IReadOnlyCollection<decimal> ratiosOfSystemsThatReported)
    {
        if (ratiosOfSystemsThatReported.Count < SmallestFleet)
            return null;
        var sorted = ratiosOfSystemsThatReported.Order().ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2m;
    }

    /// <summary>What this installation should make on a day of this month (BR-P1); nothing before its design is recorded.</summary>
    public static decimal ExpectedKwh(Installation installation, int month) =>
        installation.SystemSizeKw is { } size ? ExpectedKwh(size, installation.Address.State, month) : 0m;

    /// <summary>A day's ratio: what it made of what it should; null when it said nothing, or should make nothing.</summary>
    public static decimal? RatioOf(decimal? actualKwh, decimal expectedKwh) =>
        actualKwh is { } kwh && expectedKwh > 0 ? kwh / expectedKwh : null;

    /// <summary>
    /// One date of the fleet (BR-P2): each running system's day, as what it made (null when it said nothing) and what it
    /// should have. The middle of the ratios of those that reported, how many reported and ran, and how many needed a
    /// look, each judged against that middle as every view judges it.
    /// </summary>
    public static FleetDaySummary SummarizeFleetDay(IReadOnlyCollection<(decimal? ActualKwh, decimal ExpectedKwh)> running)
    {
        var median = FleetMedianRatio(running.Select(s => RatioOf(s.ActualKwh, s.ExpectedKwh)).OfType<decimal>().ToList());
        return new FleetDaySummary(median, running.Count(s => s.ActualKwh is not null), running.Count,
            running.Count(s => NeedsALook(HealthOf(s.ActualKwh, s.ExpectedKwh, median))));
    }

    /// <summary>
    /// Whether a day's health asks the office to look (FR-P2): anything short of Excellent, Offline included. The
    /// dashboard's worst list and the fleet's trend count the same systems.
    /// </summary>
    public static bool NeedsALook(ProductionHealth health) => health != ProductionHealth.Excellent;

    /// <summary>
    /// How a day went (BR-P2). <paramref name="actualKwh"/> is null when the day has no readings at all, which is
    /// Offline whatever the fleet did. <paramref name="fleetMedianRatio"/> is the day's middle ratio, or null when
    /// too few systems reported: then the ratio is read as it is, as it was before ADR 15.
    /// </summary>
    public static ProductionHealth HealthOf(decimal? actualKwh, decimal expectedKwh, decimal? fleetMedianRatio)
    {
        if (actualKwh is not { } actual)
            return ProductionHealth.Offline;
        // A system with no expected production at all can only be judged as having met it
        if (expectedKwh <= 0)
            return ProductionHealth.Excellent;

        var ratio = actual / expectedKwh;
        // Against the fleet when there is one: on a dark day its middle is low too, and a system that kept pace
        // with its neighbours is healthy even though it made little.
        var measured = fleetMedianRatio is { } median && median > 0 ? ratio / median : ratio;
        return measured switch
        {
            >= 0.90m => ProductionHealth.Excellent,
            >= 0.80m => ProductionHealth.Good,
            >= 0.60m => ProductionHealth.Warning,
            _ => ProductionHealth.Critical
        };
    }
}

/// <summary>A date of the fleet, worked out (<see cref="Production.SummarizeFleetDay"/>).</summary>
public sealed record FleetDaySummary(decimal? MedianRatio, int Reporting, int Running, int NeedsALook);
