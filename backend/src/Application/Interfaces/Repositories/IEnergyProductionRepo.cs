using Domain.Entities;

namespace Application.Interfaces.Repositories;

/// <summary>Each installation's local days, added up from its readings (FR-P1), and each date's fleet: what the production views read.</summary>
public interface IEnergyProductionRepo
{
    /// <summary>
    /// Every installation's days from <paramref name="from"/> up to, not including, <paramref name="to"/>: what the
    /// fleet's day lists its systems from (FR-P2), read by the day's index.
    /// </summary>
    Task<IReadOnlyList<(int InstallationId, DateOnly Day, int ActualWh, int ReadingCount)>> GetFleetDaysAsync(DateOnly from, DateOnly to);

    /// <summary>One installation's days from <paramref name="from"/> up to, not including, <paramref name="to"/>, by the key.</summary>
    Task<IReadOnlyList<(DateOnly Day, int ActualWh, int ReadingCount)>> GetDaysAsync(int installationId, DateOnly from, DateOnly to);

    /// <summary>
    /// The fleet's dates from <paramref name="from"/> up to, not including, <paramref name="to"/>, as the rollup job
    /// keeps them (ADR 15): a date it hasn't worked out yet has no row.
    /// </summary>
    Task<IReadOnlyList<FleetDay>> GetFleetSummariesAsync(DateOnly from, DateOnly to);

    /// <summary>Marks a date for the rollup job to work out again, in the caller's transaction; a date already marked stays marked once.</summary>
    Task MarkFleetDateAsync(DateOnly day);
}
