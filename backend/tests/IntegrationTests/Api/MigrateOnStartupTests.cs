using FluentAssertions;
using Infrastructure.Data;
using Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using TestUtilities.Database;

namespace IntegrationTests.Api;

// Database:MigrateOnStartup (docs/operations.md, Configuration): the API applies its migrations when it starts only
// when the settings ask for it. Development asks; every other environment doesn't unless its settings say so.
public class MigrateOnStartupTests(PostgresFixture database) : ApiTestBase(database)
{
    private readonly PostgresFixture _database = database;
    private string? _empty;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SwitchedOn_EmptyDatabase_TheApiMigratesItAndStarts()
    {
        // Arrange - a database with no schema at all, as on the deployed site's first start
        var empty = _empty = await _database.CreateEmptyDatabaseAsync();
        // Act - Production, so nothing but the setting asks for the migrations
        var client = CreateClient(environment: "Production", settings: new Dictionary<string, string>
        {
            ["ConnectionStrings:Default"] = empty,
            ["Database:MigrateOnStartup"] = "true"
        });
        var response = await client.GetAsync("/health/ready", Ct);

        // Assert - every migration applied, and the first Admin created on the new schema
        response.IsSuccessStatusCode.Should().BeTrue();
        await using var context = ContextOn(empty);
        (await context.Database.GetPendingMigrationsAsync(Ct)).Should().BeEmpty();
        (await context.Users.CountAsync(u => u.Email == TestAdmin.Email, Ct)).Should().Be(1);
    }

    [Fact]
    public async Task NotSet_EmptyDatabase_TheApiLeavesItUntouched()
    {
        // Arrange
        var empty = _empty = await _database.CreateEmptyDatabaseAsync();
        // Act - the API can't start without its tables (the first Admin's check needs them)
        var start = () => CreateClient(environment: "Production",
            settings: new Dictionary<string, string> { ["ConnectionStrings:Default"] = empty });

        // Assert - and it didn't create them
        start.Should().Throw<PostgresException>().Where(e => e.SqlState == PostgresErrorCodes.UndefinedTable);
        await using var context = ContextOn(empty);
        (await context.Database.GetAppliedMigrationsAsync(Ct)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Production", false)]
    [InlineData("Testing", false)]
    [InlineData("Development", true)]
    public void Setting_ByEnvironment(string environment, bool expected)
    {
        CreateClient(environment: environment);

        ApiServices.GetRequiredService<IOptions<DatabaseOptions>>().Value.MigrateOnStartup.Should().Be(expected);
    }

    public override async ValueTask DisposeAsync()
    {
        // The API stops first (the base class), then the extra database goes
        await base.DisposeAsync();
        if (_empty is not null)
            await _database.DropDatabaseAsync(_empty);
    }

    private static AppDbContext ContextOn(string connectionString) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);
}
