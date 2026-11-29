using Application.Interfaces.Repositories;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class EnergyProductionRepo(AppDbContext context) : IEnergyProductionRepo
{
    public async Task<IReadOnlyList<(int InstallationId, DateOnly Day, int ActualWh, int ReadingCount)>> GetFleetDaysAsync(
        DateOnly from, DateOnly to)
    {
        var rows = await context.EnergyProduction.AsNoTracking()
            .Where(p => p.Day >= from && p.Day < to)
            .Select(p => new { p.InstallationId, p.Day, p.ActualWh, p.ReadingCount })
            .ToListAsync();
        return rows.Select(r => (r.InstallationId, r.Day, r.ActualWh, r.ReadingCount)).ToList();
    }
}
