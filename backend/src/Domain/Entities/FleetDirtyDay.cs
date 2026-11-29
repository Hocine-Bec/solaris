namespace Domain.Entities;

/// <summary>
/// A date whose <see cref="FleetDay"/> is out of date: marked when a system's rollup for it is written (in the same
/// statement) or when a system is switched on, and cleared by the job that works the date out again (ADR 17).
/// </summary>
public class FleetDirtyDay
{
    public DateOnly Day { get; set; }
}
