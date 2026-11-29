using Infrastructure.Settings;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Infrastructure.Health;

/// <summary>
/// The readiness check (docs/operations.md, Health and logging): one <c>SELECT 1</c> to the API's database, on a
/// connection of its own with limits of its own, so a database that hangs gets an answer in about 4 seconds.
/// <para>
/// Not through the API's pool and its default limits: when a frozen server never answers, Npgsql meets a cancelled
/// query by sending the server a cancel request and waiting for it, which held a check for 60 seconds; and every
/// probe during the hang would hold one of the pool's connections. Here a timeout drops the connection at once.
/// </para>
/// </summary>
public sealed class DatabaseHealthCheck(IOptions<ConnectionStringsOptions> connectionStrings) : IHealthCheck
{
    public const string Name = "database";

    /// <summary>The tag of the checks <c>/health/ready</c> runs; <c>/health/live</c> runs none.</summary>
    public const string ReadinessTag = "ready";

    /// <summary>The longest the check waits to connect, and then for the answer: 2 seconds each.</summary>
    public const int LimitSeconds = 2;

    private readonly string _connectionString = new NpgsqlConnectionStringBuilder(connectionStrings.Value.Default)
    {
        Timeout = LimitSeconds,
        CommandTimeout = LimitSeconds,
        // On a timeout, drop the connection rather than ask the server, which may be the thing not answering
        CancellationTimeout = -1,
        // A connection used once: a broken one is never handed to a request, and a hang holds none of the pool's
        Pooling = false
    }.ConnectionString;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The reason goes to the log through the health check service, never to the public response
            return new HealthCheckResult(context.Registration.FailureStatus, "The database can't be reached.",
                exception);
        }
    }
}
