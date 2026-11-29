namespace Domain.Entities;

/// <summary>
/// One date of the fleet, as every view judges it (BR-P2, ADR 15): the middle of the ratios of the systems that
/// reported that date, how many reported and how many were running, and how many needed a look. Kept current by the
/// rollup job from the dates it marks (<see cref="FleetDirtyDay"/>); a system's health is still worked out when read,
/// against <see cref="MedianRatio"/>.
/// </summary>
public class FleetDay
{
    /// <summary>The date, each system's own local date (BR-P4), as its rollup has it.</summary>
    public DateOnly Day { get; set; }

    /// <summary>The middle ratio; null when fewer than ten systems reported, and each is then judged alone.</summary>
    public decimal? MedianRatio { get; set; }

    /// <summary>The systems with at least one reading that date.</summary>
    public int Reporting { get; set; }

    /// <summary>The systems switched on that date: Active, or deactivated since, up to their deactivation's date.</summary>
    public int Running { get; set; }

    /// <summary>The running systems that weren't Excellent, Offline included: the dashboard's own rule (FR-P2).</summary>
    public int NeedsALook { get; set; }

    /// <summary>When the date was last worked out.</summary>
    public DateTime ComputedAt { get; set; }
}
