using System.ComponentModel.DataAnnotations;
using Npgsql;

namespace Infrastructure.Settings;

/// <summary>The <c>ConnectionStrings</c> section; <c>ConnectionStrings__Default</c> as an environment variable.</summary>
public sealed class ConnectionStringsOptions
{
    public const string SectionName = "ConnectionStrings";

    /// <summary>The PostgreSQL database of the API and of Hangfire. A secret: it holds a password.</summary>
    [Required]
    public string Default { get; set; } = string.Empty;

    /// <summary>
    /// Whether Npgsql can read it. Checked at startup, so a malformed one stops the API with a message that names the
    /// setting: Npgsql's own error, at the first connection, would print the whole string, password included.
    /// </summary>
    public static bool IsWellFormed(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            return true; // [Required] reports it
        try
        {
            _ = new NpgsqlConnectionStringBuilder(connectionString);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
