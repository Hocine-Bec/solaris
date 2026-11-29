using Application.Common.Models;

namespace Application.Errors;

public static class ProductionErrors
{
    /// <summary>Before Solaris existed; no system can have produced anything.</summary>
    public const int EarliestYear = 2000;

    /// <summary>Far enough ahead for any plan, and near enough to catch a typed year that is nonsense.</summary>
    public const int LatestYear = 2100;

    public static readonly Error NotAYear =
        new(ErrorKind.Invalid, "validation_failed", $"Year must be between {EarliestYear} and {LatestYear}.", "Year");

    /// <summary>The longest range of the fleet's days one request reads (FR-P5): a quarter.</summary>
    public const int LongestRangeDays = 92;

    public static readonly Error NotARange =
        new(ErrorKind.Invalid, "validation_failed",
            $"From and To are dates (yyyy-MM-dd), From on or before To, at most {LongestRangeDays} days apart counting both.", "From");

    public static readonly Error NotAMonth =
        new(ErrorKind.Invalid, "validation_failed", "Month must be between 1 and 12.", "Month");
}
