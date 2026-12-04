using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using Infrastructure.Health;
using Infrastructure.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using TestUtilities.Database;

namespace IntegrationTests.Api;

// /health/live answers while the process is up; /health/ready only while the database answers (docs/operations.md,
// Health and logging). Both are open to anyone and say nothing but the status.
public class HealthTests(PostgresFixture database) : ApiTestBase(database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_SignedOut_AnswersHealthy(string path)
    {
        var response = await CreateClient().GetAsync(path, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Be("Healthy");
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_AskedWithHead_AnswersOk(string path)
    {
        // Uptime monitors often ask with HEAD; anything else would read as the site being down
        using var request = new HttpRequestMessage(HttpMethod.Head, path);

        var response = await CreateClient().SendAsync(request, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ready_ACheckFails_Answers503WithTheStatusOnly()
    {
        // Arrange - a readiness check that fails with a reason that mustn't reach the response
        var client = CreateClient(services => services.AddHealthChecks().AddCheck("failing",
            () => HealthCheckResult.Unhealthy("secret reason"), tags: [DatabaseHealthCheck.ReadinessTag]));

        // Act
        var response = await client.GetAsync("/health/ready", Ct);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Be("Unhealthy");
    }

    [Fact]
    public async Task Live_ACheckFails_StillAnswersHealthy()
    {
        // Arrange - the same failing check: liveness runs none, so a database outage doesn't restart the API
        var client = CreateClient(services => services.AddHealthChecks().AddCheck("failing",
            () => HealthCheckResult.Unhealthy(), tags: [DatabaseHealthCheck.ReadinessTag]));

        // Act
        var response = await client.GetAsync("/health/live", Ct);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Health_PostSignedOut_IsRefusedLikeAnyClosedRoute()
    {
        // Only GET is open: any other method reaches the framework's 405 endpoint, which is closed by default (ADR 9)
        var response = await CreateClient().PostAsync("/health/ready", null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public void DatabaseCheck_IsTaggedForReadiness()
    {
        CreateClient();

        var registration = ApiServices.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
            .Single(r => r.Name == DatabaseHealthCheck.Name);

        registration.Tags.Should().BeEquivalentTo([DatabaseHealthCheck.ReadinessTag]);
    }

    [Fact]
    public async Task DatabaseCheck_DatabaseAnswers_IsHealthy()
    {
        var result = await CheckAsync(ConnectionString);

        result.Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task DatabaseCheck_NothingListening_IsUnhealthy()
    {
        // A port nothing listens on, so the connection is refused at once
        var result = await CheckAsync("Host=127.0.0.1;Port=1;Database=solaris;Username=postgres;Password=x");

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Exception.Should().NotBeNull();
    }

    [Fact]
    public async Task DatabaseCheck_ServerNeverAnswers_IsUnhealthyWithinItsLimit()
    {
        // Arrange - a server that accepts the connection and then says nothing, like a frozen database
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var accepting = silent.AcceptTcpClientAsync(Ct).AsTask();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        var started = Stopwatch.StartNew();

        // Act
        var result = await CheckAsync($"Host=127.0.0.1;Port={port};Database=solaris;Username=postgres;Password=x");
        var elapsed = started.Elapsed;

        // Assert - the connection was taken, and refused within the connect limit, with a second's margin
        using var accepted = await accepting;
        result.Status.Should().Be(HealthStatus.Unhealthy);
        elapsed.Should().BeLessThan(TimeSpan.FromSeconds(DatabaseHealthCheck.LimitSeconds + 1));
    }

    private static Task<HealthCheckResult> CheckAsync(string connectionString) =>
        new DatabaseHealthCheck(Options.Create(new ConnectionStringsOptions { Default = connectionString }))
            .CheckHealthAsync(ContextFor(), Ct);

    private static HealthCheckContext ContextFor() => new()
    {
        Registration = new HealthCheckRegistration(DatabaseHealthCheck.Name, _ => null!, HealthStatus.Unhealthy, null)
    };
}
