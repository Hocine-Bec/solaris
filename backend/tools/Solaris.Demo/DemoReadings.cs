using Npgsql;
using NpgsqlTypes;

namespace Solaris.Demo;

/// <summary>
/// The demo systems' readings, each from its switch-on to <c>now</c> (or until it stopped), written with <c>COPY</c>:
/// a year of a fleet is hundreds of thousands of rows. <c>COPY</c> bypasses the ingestion statement that marks the
/// days for the rollup job, so every day with readings is marked here, and RollupJob adds them up within a minute of
/// the API running (BR-P3).
/// </summary>
public static class DemoReadings
{
    public static async Task<(long Readings, int Days)> WriteAsync(NpgsqlConnection connection,
        IReadOnlyList<DemoDevice> devices, DateTime now, CancellationToken ct)
    {
        long readings = 0;
        await using (var writer = await connection.BeginBinaryImportAsync(
                         "COPY energy_readings (installation_id, slot_start, energy_wh) FROM STDIN (FORMAT BINARY)", ct))
        {
            writer.Timeout = TimeSpan.FromMinutes(10);
            foreach (var device in devices)
                foreach (var (slotStart, energyWh) in DemoProduction.Between(device, device.ActivatedAt, device.SilentSince ?? now))
                {
                    await writer.StartRowAsync(ct);
                    await writer.WriteAsync(device.InstallationId, NpgsqlDbType.Integer, ct);
                    await writer.WriteAsync(slotStart, NpgsqlDbType.TimestampTz, ct);
                    await writer.WriteAsync(energyWh, NpgsqlDbType.Integer, ct);
                    readings++;
                }
            await writer.CompleteAsync(ct);
        }

        await using var mark = new NpgsqlCommand("""
            INSERT INTO production_dirty_days (installation_id, day)
            SELECT DISTINCT r.installation_id, (r.slot_start AT TIME ZONE i.time_zone)::date
            FROM energy_readings r JOIN installations i ON i.id = r.installation_id
            ON CONFLICT DO NOTHING
            """, connection);
        var days = await mark.ExecuteNonQueryAsync(ct);
        return (readings, days);
    }
}
