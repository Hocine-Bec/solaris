using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Solaris.Demo;

/// <summary>
/// The seed's one rule: it never runs on a database that holds anything but the first Admin, the account the API
/// creates from its settings when it starts. Anything else means data someone made, which the demo must not mix with.
/// </summary>
public static class Guard
{
    public static async Task<string?> WhyNotEmptyAsync(AppDbContext context, CancellationToken ct)
    {
        var found = new List<string>();
        if (await context.Leads.AnyAsync(ct)) found.Add("leads");
        if (await context.Customers.AnyAsync(ct)) found.Add("customers");
        if (await context.Installations.AnyAsync(ct)) found.Add("installations");
        if (await context.EnergyReadings.AnyAsync(ct)) found.Add("readings");
        if (await context.OutboxMessages.AnyAsync(ct)) found.Add("notifications");
        if (await context.EmailDeliveries.AnyAsync(ct)) found.Add("email deliveries");
        var users = await context.Users.CountAsync(ct);
        if (users > 1) found.Add($"{users} staff accounts");

        return found.Count == 0
            ? null
            : $"This database already holds {string.Join(", ", found)}: the demo is only seeded into an empty one, " +
              "with at most the first Admin.";
    }
}
