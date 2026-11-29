namespace Infrastructure.Settings;

/// <summary>The <c>Database</c> section: what the API does to its database when it starts.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>
    /// Applies the pending migrations at startup, before the first Admin is checked and before anything is served.
    /// Off by default; on in Development and in the deployed compose file, where one API instance runs, so no two
    /// instances migrate at once (docs/operations.md, Deployment).
    /// </summary>
    public bool MigrateOnStartup { get; set; }
}
