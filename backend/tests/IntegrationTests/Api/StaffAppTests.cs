using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using TestUtilities.Database;

namespace IntegrationTests.Api;

// The staff app served by the API itself (StaffApp:Root), as on a host with one container: the same answers Caddy
// gives in the compose deploy (docs/operations.md, Deployment).
public class StaffAppTests(PostgresFixture database) : ApiTestBase(database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Index = "<!doctype html><title>Solaris staff</title>";
    private static readonly string Script = string.Concat(Enumerable.Repeat("console.log('solaris');", 200));

    private readonly string _build = Directory.CreateTempSubdirectory("solaris-staff-").FullName;

    /// <summary>A build as Vite writes it: index.html, and the assets named after their content.</summary>
    private HttpClient Serving(bool followRedirects = false)
    {
        File.WriteAllText(Path.Combine(_build, "index.html"), Index);
        Directory.CreateDirectory(Path.Combine(_build, "assets"));
        File.WriteAllText(Path.Combine(_build, "assets", "index-1a2b3c.js"), Script);
        File.WriteAllText(Path.Combine(_build, "favicon.svg"), "<svg/>");
        return CreateClient(settings: new Dictionary<string, string> { ["StaffApp:Root"] = _build }, followRedirects: followRedirects);
    }

    [Theory]
    [InlineData("/", "/crm/")]
    [InlineData("/crm", "/crm/")]
    [InlineData("/crm?next=leads", "/crm/?next=leads")]
    public async Task TheSitesRoot_AndTheAppsWithoutItsSlash_RedirectToTheApp(string path, string location)
    {
        var response = await Serving().GetAsync(path, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.OriginalString.Should().Be(location);
    }

    [Theory]
    [InlineData("/crm/")]
    [InlineData("/crm/leads/42")]
    [InlineData("/crm/production?month=2026-11")]
    public async Task TheAppsRoutes_GetItsIndex_CheckedOnEachVisit(string path)
    {
        var response = await Serving().GetAsync(path, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/html");
        response.Headers.CacheControl!.NoCache.Should().BeTrue();
        (await response.Content.ReadAsStringAsync(Ct)).Should().Be(Index);
    }

    [Fact]
    public async Task AnAsset_IsCachedForAYear_AndCompressed()
    {
        var client = Serving();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/crm/assets/index-1a2b3c.js");
        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));

        var response = await client.SendAsync(request, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.ToString().Should().Be("public, max-age=31536000, immutable");
        response.Content.Headers.ContentEncoding.Should().Equal("gzip");
    }

    [Fact]
    public async Task AFileOutsideTheAssets_IsCheckedOnEachVisit()
    {
        var response = await Serving().GetAsync("/crm/favicon.svg", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoCache.Should().BeTrue();
    }

    [Fact]
    public async Task TheApi_StaysTheApis_AndIsNeverCompressed()
    {
        // Compressing the API's answers, which carry secrets, would open them to BREACH
        var client = Serving();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));

        var response = await client.SendAsync(request, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentEncoding.Should().BeEmpty();
    }

    [Fact]
    public async Task OnlyReads_GetTheApp()
    {
        var response = await Serving().PostAsync("/crm/leads", new StringContent(""), Ct);

        response.StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task WithoutTheSetting_TheApiServesNoFiles()
    {
        // An unknown path, as any other: the API's own answer (401 signed out), never the app nor a redirect to it
        var client = CreateClient(followRedirects: false);

        foreach (var path in new[] { "/crm/", "/" })
            (await client.GetAsync(path, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task EveryAnswer_CarriesTheSecurityHeaders()
    {
        var response = await CreateClient().GetAsync("/health/live", Ct);

        response.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        response.Headers.GetValues("X-Frame-Options").Should().Equal("DENY");
        response.Headers.GetValues("Referrer-Policy").Should().Equal("strict-origin-when-cross-origin");
    }

    [Fact]
    public void AFolderWithoutTheAppsIndex_StopsTheApiAtStartup()
    {
        // An empty folder: a wrong path, or a build that didn't run
        var act = () => CreateClient(settings: new Dictionary<string, string> { ["StaffApp:Root"] = _build });

        act.Should().Throw<Exception>().Where(e => e.ToString().Contains("StaffApp:Root"));
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Directory.Delete(_build, recursive: true);
    }
}
