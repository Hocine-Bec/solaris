using System.Diagnostics;
using Domain.Entities;
using Domain.Enums;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using ProductionRules = Domain.Common.Production;

namespace Infrastructure.Production;

/// <summary>
/// What one run of the rollup did: how many batches and days it added up, how many of the fleet's dates it worked
/// out again, and how long it all took.
/// </summary>
public sealed record RollupResult(int Batches, int Days, TimeSpan Took, int FleetDays = 0);

/// <summary>
/// A Hangfire job, every minute: adds up the local days the ingestion marked (BR-P3), until none is left. Each batch
/// is one statement: it claims up to <see cref="BatchSize"/> marked days — <c>SKIP LOCKED</c>, so two runs never take
/// the same day — sums each day's readings over its own local hours (BR-P4), and writes the rows. A day is always
/// added up from all its readings, so doing it twice gives the same row, and a crash before the commit hands the
/// claimed days back.
///
/// A reading that lands while its day is being added up waits for this statement's lock on the mark, then marks the
/// day again once it commits: the next batch adds it up with that reading in it, so nothing is lost.
///
/// The same statement marks each date it wrote in <c>fleet_dirty_days</c>, in date order, so two runs marking the same
/// dates take their locks in the same order and can't deadlock. Then a second step works those dates out again, one
/// level up (ADR 17): it claims marked dates the same way, reads their rollups and the installations, and writes each
/// date's <see cref="FleetDay"/> (BR-P2, ADR 15). A date marked again while it is being worked out waits for that
/// claim, then stays marked, and the next batch works it out with the new rollup: a median is never left stale.
/// </summary>
public sealed class RollupJob(AppDbContext context, ILogger<RollupJob> logger)
{
    public const string RecurringJobId = "production-rollup";

    /// <summary>How many marked days one statement claims: 1,000.</summary>
    public int BatchSize { get; init; } = 1000;

    /// <summary>How many marked dates one fleet batch claims: 50.</summary>
    public int FleetBatchSize { get; init; } = 50;

    /// <summary>
    /// Claims up to <c>@limit</c> marked dates and returns them: <c>SKIP LOCKED</c>, so two runs never take the same
    /// date, and the claim holds each date's lock until its batch commits. Public, so a test can hold a claim open.
    /// </summary>
    public const string ClaimFleetDatesSql = """
        DELETE FROM fleet_dirty_days
        WHERE day IN (SELECT day FROM fleet_dirty_days ORDER BY day FOR UPDATE SKIP LOCKED LIMIT @limit)
        RETURNING day AS "Value"
        """;

    public async Task<RollupResult> RunAsync(CancellationToken cancellationToken)
    {
        var started = Stopwatch.StartNew();
        int batches = 0, days = 0, batch;
        do
        {
            batch = await RollUpBatchAsync(cancellationToken);
            if (batch > 0)
                batches++;
            days += batch;
        } while (batch == BatchSize && !cancellationToken.IsCancellationRequested);

        // One level up: the dates those days belong to, each worked out again across the fleet
        int fleetDays = 0, fleetBatch;
        do
        {
            fleetBatch = await RecalculateFleetBatchAsync(cancellationToken);
            fleetDays += fleetBatch;
        } while (fleetBatch == FleetBatchSize && !cancellationToken.IsCancellationRequested);

        if (days > 0 || fleetDays > 0)
            logger.LogInformation("Added up {Days} production days in {Batches} batches and {FleetDays} fleet dates ({Seconds:0.0} s)",
                days, batches, fleetDays, started.Elapsed.TotalSeconds);
        return new RollupResult(batches, days, started.Elapsed, fleetDays);
    }

    private async Task<int> RollUpBatchAsync(CancellationToken cancellationToken)
    {
        // A local day starts at its own midnight in the installation's zone, so it is 92, 96 or 100 slots long
        var rows = await context.Database.SqlQuery<int>($"""
            WITH claimed AS (
              DELETE FROM production_dirty_days
              WHERE ctid IN (SELECT ctid FROM production_dirty_days FOR UPDATE SKIP LOCKED LIMIT {BatchSize})
              RETURNING installation_id, day
            ), summed AS (
              SELECT c.installation_id, c.day,
                     coalesce(sum(r.energy_wh), 0)::int AS actual_wh, count(r.slot_start)::int AS reading_count
              FROM claimed c
              JOIN installations i ON i.id = c.installation_id
              LEFT JOIN energy_readings r
                ON r.installation_id = c.installation_id
               AND r.slot_start >= (c.day::timestamp AT TIME ZONE i.time_zone)
               AND r.slot_start < ((c.day + 1)::timestamp AT TIME ZONE i.time_zone)
              GROUP BY c.installation_id, c.day
            ), written AS (
              INSERT INTO energy_production (installation_id, day, actual_wh, reading_count, computed_at)
              SELECT installation_id, day, actual_wh, reading_count, now() FROM summed
              ON CONFLICT (installation_id, day) DO UPDATE
                SET actual_wh = excluded.actual_wh, reading_count = excluded.reading_count,
                    computed_at = excluded.computed_at
              RETURNING 1
            ), marked AS (
              -- The fleet's dates these days belong to, for the second step; in date order, so two runs can't deadlock
              INSERT INTO fleet_dirty_days (day)
              SELECT DISTINCT day FROM summed ORDER BY day
              ON CONFLICT DO NOTHING
            )
            SELECT count(*)::int AS "Value" FROM written
            """).ToListAsync(cancellationToken);
        return rows[0];
    }

    /// <summary>
    /// Claims a batch of marked dates and works each out again, in one transaction: a crash before the commit hands the
    /// dates back. The rules are the Domain's (BR-P1, BR-P2): which systems were running, what each should make, the
    /// middle of the ratios and how many needed a look.
    /// </summary>
    private async Task<int> RecalculateFleetBatchAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var dates = await context.Database
            .SqlQueryRaw<DateOnly>(ClaimFleetDatesSql, new NpgsqlParameter("limit", FleetBatchSize))
            .ToListAsync(cancellationToken);
        if (dates.Count == 0)
            return 0;

        // A row added up from no readings at all means the same as no row: that system said nothing
        var made = (await context.EnergyProduction.AsNoTracking()
                .Where(p => dates.Contains(p.Day) && p.ReadingCount > 0)
                .Select(p => new { p.InstallationId, p.Day, p.ActualWh })
                .ToListAsync(cancellationToken))
            .ToDictionary(p => (p.InstallationId, p.Day), p => p.ActualWh / (decimal)EnergyReading.WhPerKwh);
        var fleet = (await context.Installations.AsNoTracking()
                .Include(i => i.Address)
                .Where(i => i.Status == InstallationStatus.Active || i.Status == InstallationStatus.Deactivated)
                .ToListAsync(cancellationToken))
            .Select(i => (Installation: i, Days: i.ProducingDays()))
            .Where(p => p.Days is not null)
            .Select(p => (p.Installation, From: p.Days!.Value.From, Until: p.Days.Value.Until))
            .ToList();

        foreach (var date in dates)
        {
            var running = fleet
                .Where(p => date >= p.From && (p.Until is not { } until || date <= until))
                .Select(p => (made.TryGetValue((p.Installation.Id, date), out var kwh) ? kwh : (decimal?)null,
                    ProductionRules.ExpectedKwh(p.Installation, date.Month)))
                .ToList();
            var summary = ProductionRules.SummarizeFleetDay(running);
            await context.Database.ExecuteSqlAsync($"""
                INSERT INTO fleet_days (day, median_ratio, reporting, running, needs_a_look, computed_at)
                VALUES ({date}, {summary.MedianRatio}, {summary.Reporting}, {summary.Running}, {summary.NeedsALook}, now())
                ON CONFLICT (day) DO UPDATE
                  SET median_ratio = excluded.median_ratio, reporting = excluded.reporting, running = excluded.running,
                      needs_a_look = excluded.needs_a_look, computed_at = excluded.computed_at
                """, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return dates.Count;
    }
}
