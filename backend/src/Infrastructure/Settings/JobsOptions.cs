using System.ComponentModel.DataAnnotations;

namespace Infrastructure.Settings;

/// <summary>The <c>Jobs</c> section: Hangfire's server in the API.</summary>
public sealed class JobsOptions
{
    public const string SectionName = "Jobs";

    /// <summary>
    /// How many jobs run at once, 1 to 20. Unset, Hangfire's own default (five per processor, at most 20). A database
    /// with few connections (a small hosted plan) needs fewer: each running job holds one.
    /// </summary>
    [Range(1, 20)]
    public int? WorkerCount { get; set; }
}
