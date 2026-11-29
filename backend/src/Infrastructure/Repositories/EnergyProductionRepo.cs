using Application.Interfaces.Repositories;
using Domain.Entities;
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

    public async Task<IReadOnlyList<(DateOnly Day, int ActualWh, int ReadingCount)>> GetDaysAsync(
        int installationId, DateOnly from, DateOnly to)
    {
        var rows = await context.EnergyProduction.AsNoTracking()
            .Where(p => p.InstallationId == installationId && p.Day >= from && p.Day < to)
            .OrderBy(p => p.Day)
            .Select(p => new { p.Day, p.ActualWh, p.ReadingCount })
            .ToListAsync();
        return rows.Select(r => (r.Day, r.ActualWh, r.ReadingCount)).ToList();
    }

    public async Task<IReadOnlyList<FleetDay>> GetFleetSummariesAsync(DateOnly from, DateOnly to) =>
        await context.FleetDays.AsNoTracking()
            .Where(d => d.Day >= from && d.Day < to)
            .OrderBy(d => d.Day)
            .ToListAsync();

    public Task MarkFleetDateAsync(DateOnly day) =>
        context.Database.ExecuteSqlAsync($"INSERT INTO fleet_dirty_days (day) VALUES ({day}) ON CONFLICT DO NOTHING");
}
