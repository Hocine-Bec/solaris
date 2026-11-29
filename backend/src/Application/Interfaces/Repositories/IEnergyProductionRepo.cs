namespace Application.Interfaces.Repositories;

/// <summary>Each installation's local days, added up from its readings (FR-P1): what the production views read.</summary>
public interface IEnergyProductionRepo
{
    /// <summary>
    /// Every installation's days from <paramref name="from"/> up to, not including, <paramref name="to"/>: what the fleet's
    /// days are judged from (BR-P2), read by the day's index.
    /// </summary>
    Task<IReadOnlyList<(int InstallationId, DateOnly Day, int ActualWh, int ReadingCount)>> GetFleetDaysAsync(DateOnly from, DateOnly to);
}
