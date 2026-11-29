using Application.Common.Security;
using Application.Interfaces.Services;
using Domain.Entities;
using Domain.Enums;
using FluentAssertions;
using Infrastructure.Auth;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Solaris.Demo;
using TestUtilities.Base;
using TestUtilities.Database;

namespace IntegrationTests.Demo;

// The deployed site's demo data (docs/operations.md, Demo data): made through the Domain's own rules, on an empty
// database only.
public class SeederTests(PostgresFixture database) : IntegrationTestBase(database)
{
    private const string Password = "Demo#2026pw";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

    private Task<Seeder.Result> SeedAsync() => new Seeder(Context, new PasswordHasher(), Password, Now).SeedAsync(Ct);

    [Fact]
    public async Task Seed_EmptyDatabase_FillsEveryStatusOfTheLeadsAndThePipeline()
    {
        await SeedAsync();
        ClearTracking();

        // Every converted lead has its installation: the Active ones, the deactivated, five stages of the pipeline,
        // the cancelled, and a returning customer's second
        var converted = Seeder.ActiveCount + Seeder.DeactivatedCount + 5 * Seeder.AtEachStage + Seeder.CancelledCount + 1;
        var leads = await Context.Leads.GroupBy(l => l.Status).ToDictionaryAsync(g => g.Key, g => g.Count(), Ct);
        leads.Should().BeEquivalentTo(new Dictionary<LeadStatus, int>
        {
            [LeadStatus.New] = 16, [LeadStatus.Contacted] = 14, [LeadStatus.Disqualified] = 10, [LeadStatus.Lost] = 10,
            [LeadStatus.Converted] = converted
        });
        var installations = await Context.Installations.GroupBy(i => i.Status).ToDictionaryAsync(g => g.Key, g => g.Count(), Ct);
        installations.Should().BeEquivalentTo(new Dictionary<InstallationStatus, int>
        {
            [InstallationStatus.Survey] = Seeder.AtEachStage + 1, [InstallationStatus.Design] = Seeder.AtEachStage,
            [InstallationStatus.Permits] = Seeder.AtEachStage, [InstallationStatus.Installation] = Seeder.AtEachStage,
            [InstallationStatus.Inspection] = Seeder.AtEachStage, [InstallationStatus.Active] = Seeder.ActiveCount,
            [InstallationStatus.Cancelled] = Seeder.CancelledCount, [InstallationStatus.Deactivated] = Seeder.DeactivatedCount
        });
        // A returning customer: one customer, two installations (BR-L3)
        (await Context.Customers.CountAsync(Ct)).Should().Be(converted - 1);
        (await Context.Customers.CountAsync(c => c.Installations.Count == 2, Ct)).Should().Be(1);
    }

    [Fact]
    public async Task Seed_Customers_FollowTheirInstallations()
    {
        await SeedAsync();
        ClearTracking();

        var customers = await Context.Customers.Include(c => c.Installations).ToListAsync(Ct);

        customers.Should().AllSatisfy(c =>
            c.Status.Should().Be(Customer.StatusFor(c.Installations.Select(i => i.Status).ToList()), "BR-C1"));
    }

    [Fact]
    public async Task Seed_EveryInstallationsHistory_IsOneStageAtATimeAndInThePast()
    {
        await SeedAsync();
        ClearTracking();

        var installations = await Context.Installations.Include(i => i.History).Include(i => i.Assignments).ToListAsync(Ct);

        installations.Should().AllSatisfy(i =>
        {
            var history = i.History.OrderBy(h => h.ChangedAt).ToList();
            history[0].FromStatus.Should().BeNull();
            history[0].ToStatus.Should().Be(InstallationStatus.Survey);
            for (var n = 1; n < history.Count; n++)
                history[n].FromStatus.Should().Be(history[n - 1].ToStatus, "each change starts where the last ended (BR-I3)");
            history[^1].ToStatus.Should().Be(i.Status);
            i.StatusChangedAt.Should().Be(history[^1].ChangedAt);
            history.Should().AllSatisfy(h => h.ChangedAt.Should().BeBefore(Now));
            i.Assignments.Should().AllSatisfy(a => (a.CompletedAt ?? a.AssignedAt).Should().BeBefore(Now));
            (i.ActivatedAt is not null).Should().Be(history.Any(h => h.ToStatus == InstallationStatus.Active));
            (i.DeviceKeyHash is not null).Should().Be(i.Status == InstallationStatus.Active, "a key only while Active (BR-T2)");
        });
    }

    [Fact]
    public async Task Seed_StillActiveDevices_CarryTheKeysTheDatabaseKnows()
    {
        var result = await SeedAsync();
        ClearTracking();

        var active = await Context.Installations.Where(i => i.Status == InstallationStatus.Active).ToDictionaryAsync(i => i.Id, Ct);

        result.Devices.Should().HaveCount(Seeder.ActiveCount + Seeder.DeactivatedCount, "the deactivated systems have readings too");
        result.StillActive.Select(d => d.InstallationId).Should().BeEquivalentTo(active.Keys);
        result.StillActive.Should().AllSatisfy(d =>
        {
            DeviceKeys.TryParse(d.DeviceKey, out var prefix, out var secret).Should().BeTrue();
            active[d.InstallationId].DeviceKeyPrefix.Should().Be(prefix);
            DeviceKeys.Matches(secret, active[d.InstallationId].DeviceKeyHash!).Should().BeTrue();
            d.TimeZone.Should().Be(active[d.InstallationId].TimeZone);
            d.SystemSizeKw.Should().Be(active[d.InstallationId].SystemSizeKw!.Value);
        });
        // Two systems stopped reporting, three and nine days ago, so the fleet's last day shows them Offline
        result.StillActive.Where(d => d.Silent).Select(d => d.SilentSince).Should().BeEquivalentTo(new DateTime?[] { Now.AddDays(-3), Now.AddDays(-9) });
    }

    [Fact]
    public async Task Seed_Accounts_SignInWithTheDemoPasswordAndNothingReachesARealAddress()
    {
        await SeedAsync();
        ClearTracking();

        var users = await Context.Users.ToListAsync(Ct);
        var hasher = new PasswordHasher();
        users.Should().AllSatisfy(u => hasher.Verify(u.PasswordHash, Password).Should().NotBe(PasswordCheck.Failed));
        users.Should().ContainSingle(u => u.Email == Seeder.AdminEmail && u.Role == UserRole.Admin && u.IsActive);
        users.Should().ContainSingle(u => u.Email == Seeder.TechnicianEmail && u.Role == UserRole.Technician && u.IsActive);
        users.Should().ContainSingle(u => !u.IsActive);

        (await Context.Leads.Select(l => l.Email).ToListAsync(Ct)).Concat(users.Select(u => u.Email))
            .Should().AllSatisfy(e => e.Should().EndWith("@example.com"));
        var outbox = await Context.OutboxMessages.ToListAsync(Ct);
        outbox.Should().HaveCount(2).And.AllSatisfy(m => m.Status.Should().Be(OutboxMessageStatus.Failed));
    }

    [Fact]
    public async Task Readings_EachSystemFromItsSwitchOn_AndEveryDayMarkedForTheRollup()
    {
        // Arrange
        var result = await SeedAsync();
        var silent = result.Devices.First(d => d.Silent);
        var connection = (NpgsqlConnection)Context.Database.GetDbConnection();
        await connection.OpenAsync(Ct);

        // Act
        var (written, days) = await DemoReadings.WriteAsync(connection, result.Devices, Now, Ct);

        // Assert - the counts the model gives, and no reading after a system stopped
        written.Should().Be(result.Devices.Sum(d => DemoProduction.Between(d, d.ActivatedAt, d.SilentSince ?? Now).LongCount()));
        (await Context.EnergyReadings.LongCountAsync(Ct)).Should().Be(written);
        (await Context.EnergyReadings.AnyAsync(r => r.InstallationId == silent.InstallationId && r.SlotStart >= silent.SilentSince, Ct))
            .Should().BeFalse();
        (await Context.EnergyReadings.AnyAsync(r => r.SlotStart >= Now, Ct)).Should().BeFalse();
        (await Context.ProductionDirtyDays.CountAsync(Ct)).Should().Be(days).And.BeGreaterThan(0);
    }

    [Fact]
    public async Task Guard_EmptyOrOnlyTheFirstAdmin_AllowsTheSeed()
    {
        (await Guard.WhyNotEmptyAsync(Context, Ct)).Should().BeNull();

        await SeedAsync(new User { Name = "First Admin", Email = "first@example.com", NormalizedEmail = "first@example.com", PasswordHash = "x", Role = UserRole.Admin, IsActive = true });

        (await Guard.WhyNotEmptyAsync(Context, Ct)).Should().BeNull();
    }

    [Fact]
    public async Task Guard_SeededOnce_RefusesTheSecondSeed()
    {
        await SeedAsync();

        (await Guard.WhyNotEmptyAsync(Context, Ct)).Should().Contain("leads").And.Contain("installations").And.Contain("staff accounts");
    }

    [Fact]
    public async Task Guard_ASecondAccount_RefusesTheSeed()
    {
        var admin = new User { Name = "First Admin", Email = "first@example.com", NormalizedEmail = "first@example.com", PasswordHash = "x", Role = UserRole.Admin, IsActive = true };
        var other = new User { Name = "Someone", Email = "someone@example.com", NormalizedEmail = "someone@example.com", PasswordHash = "x", Role = UserRole.Technician, IsActive = true };
        await SeedAsync(admin, other);

        (await Guard.WhyNotEmptyAsync(Context, Ct)).Should().Contain("2 staff accounts");
    }
}
