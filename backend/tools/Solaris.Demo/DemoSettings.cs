using Domain.Common;
using Microsoft.Extensions.Configuration;

namespace Solaris.Demo;

/// <summary>
/// What the demo tool needs, from environment variables or <c>--Name=value</c> arguments, checked before anything
/// is touched: the database, the demo accounts' password and where the device keys go.
/// </summary>
public sealed class DemoSettings
{
    /// <summary><c>ConnectionStrings__Default</c>: the database to fill. A secret.</summary>
    public string ConnectionString { get; init; } = string.Empty;

    /// <summary>
    /// <c>Demo__Password</c>: every demo account's password, shown on the site so visitors can sign in. Never in the
    /// code; it follows the password rule.
    /// </summary>
    public string Password { get; init; } = string.Empty;

    /// <summary>
    /// <c>Demo__DevicesPath</c>: the file the demo installations' device keys are written to, for the readings
    /// simulator. The only copy of the keys (the database keeps their hashes), so it is readable by its owner alone.
    /// </summary>
    public string DevicesPath { get; init; } = "demo-devices.csv";

    public static (DemoSettings? Settings, IReadOnlyList<string> Problems) From(IConfiguration configuration)
    {
        var settings = new DemoSettings
        {
            ConnectionString = configuration["ConnectionStrings:Default"] ?? string.Empty,
            Password = configuration["Demo:Password"] ?? string.Empty,
            DevicesPath = configuration["Demo:DevicesPath"] is { Length: > 0 } path ? path : "demo-devices.csv"
        };

        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(settings.ConnectionString))
            problems.Add("ConnectionStrings:Default is not set: the database to fill.");
        if (string.IsNullOrEmpty(settings.Password))
            problems.Add("Demo:Password is not set: the demo accounts' password.");
        else if (PasswordRule.Problems(settings.Password) is { Count: > 0 } weak)
            problems.Add($"Demo:Password doesn't follow the password rule: {string.Join(" ", weak)}");
        return (problems.Count == 0 ? settings : null, problems);
    }
}
