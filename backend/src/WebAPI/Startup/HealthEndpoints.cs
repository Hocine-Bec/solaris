using Infrastructure.Health;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Routing;

namespace WebAPI.Startup;

/// <summary>
/// The two health endpoints (docs/operations.md, Health and logging), open to anyone, for GET and HEAD (uptime monitors
/// often ask with HEAD). The body is only the status's name (<c>Healthy</c> or <c>Unhealthy</c>): why a check failed
/// goes to the log, not to a public response.
/// </summary>
public static class HealthEndpoints
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";

    public static WebApplication MapHealthEndpoints(this WebApplication app)
    {
        // The process is up and answering. It runs no check, so a database outage doesn't get the API restarted:
        // a restart wouldn't bring the database back.
        app.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = _ => false })
            .WithMetadata(new HttpMethodMetadata(["GET", "HEAD"]))
            .AllowAnonymous();

        // The API can serve requests: the database answers (503 if it doesn't, or not in time). The mail server isn't
        // checked: the outbox holds a new lead's emails until it is back, so an outage there doesn't stop the API.
        app.MapHealthChecks(ReadyPath, new HealthCheckOptions
            {
                Predicate = check => check.Tags.Contains(DatabaseHealthCheck.ReadinessTag)
            })
            .WithMetadata(new HttpMethodMetadata(["GET", "HEAD"]))
            .AllowAnonymous();

        return app;
    }

    /// <summary>A health request that succeeded, which a platform's probe makes again and again.</summary>
    public static bool IsHealthy(HttpContext context) =>
        context.Response.StatusCode == StatusCodes.Status200OK
        && (context.Request.Path.Equals(LivePath, StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.Equals(ReadyPath, StringComparison.OrdinalIgnoreCase));
}
