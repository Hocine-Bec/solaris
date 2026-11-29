using Domain.Common;

namespace Solaris.Demo;

/// <summary>
/// The invented people and places the demo is made of. Every email is at example.com (RFC 2606), so nothing the demo
/// sends can reach a real person, and every phone number is in 555-0100 to 555-0199, set aside for fiction.
/// </summary>
public static class Catalog
{
    public static readonly string[] FirstNames =
    [
        "Olivia", "Liam", "Emma", "Noah", "Ava", "Elijah", "Sophia", "James", "Isabella", "Lucas", "Mia", "Mateo",
        "Amelia", "Benjamin", "Harper", "Henry", "Evelyn", "Daniel", "Aaliyah", "Samuel", "Camila", "David", "Grace",
        "Joseph", "Layla", "Carter", "Nora", "Owen", "Zoe", "Wyatt", "Hannah", "Isaac", "Leah", "Gabriel", "Maya",
        "Anthony", "Aria", "Julian", "Ruby", "Ezra"
    ];

    public static readonly string[] LastNames =
    [
        "Smith", "Johnson", "Williams", "Brown", "Jones", "Garcia", "Miller", "Davis", "Rodriguez", "Martinez",
        "Hernandez", "Lopez", "Gonzalez", "Wilson", "Anderson", "Thomas", "Taylor", "Moore", "Jackson", "Martin", "Lee",
        "Perez", "Thompson", "White", "Harris", "Sanchez", "Clark", "Ramirez", "Lewis", "Robinson", "Walker", "Young",
        "Allen", "King", "Wright", "Scott", "Torres", "Nguyen", "Hill", "Flores"
    ];

    public static readonly string[] Streets =
    [
        "Maple Ave", "Oak St", "Cedar Ln", "Sunset Blvd", "Willow Way", "Pine Ridge Rd", "Highland Dr", "Lakeview Ct",
        "Mesa Verde Dr", "Juniper St", "Canyon Rd", "Magnolia Ave", "Aspen Ct", "Bluebonnet Ln", "Harbor View Dr",
        "Prairie Rose Rd", "Cypress St", "Ridgecrest Dr", "Elm Park Ave", "Desert Bloom Way"
    ];

    /// <summary>A city, its state, the first three digits of its ZIP codes, and its zone when the state's proposal is wrong.</summary>
    public sealed record City(string Name, string State, string ZipPrefix, string? TimeZone = null);

    /// <summary>Sunny places first (the first <see cref="SunnyCities"/>): most installations go there, as they would.</summary>
    public static readonly City[] Cities =
    [
        new("Phoenix", "AZ", "850"), new("Tucson", "AZ", "857"), new("San Diego", "CA", "921"),
        new("Sacramento", "CA", "958"), new("Fresno", "CA", "937"), new("Las Vegas", "NV", "891"),
        new("Austin", "TX", "787"), new("San Antonio", "TX", "782"),
        // Texas is Central, but El Paso keeps Mountain time: the zone an Admin confirms at switch-on (BR-P4)
        new("El Paso", "TX", "799", UsTimeZones.Mountain),
        new("Albuquerque", "NM", "871"), new("Denver", "CO", "802"), new("Salt Lake City", "UT", "841"),
        new("Orlando", "FL", "328"), new("Tampa", "FL", "336"), new("Raleigh", "NC", "276"), new("Atlanta", "GA", "303"),
        new("Charlotte", "NC", "282"), new("Nashville", "TN", "372"), new("Richmond", "VA", "232"),
        new("Boise", "ID", "837"), new("Portland", "OR", "972"), new("Boston", "MA", "021"),
        new("Newark", "NJ", "071"), new("Minneapolis", "MN", "554"), new("Honolulu", "HI", "968"),
        new("Reno", "NV", "895"), new("Charleston", "SC", "294"), new("Birmingham", "AL", "352"),
        new("New Orleans", "LA", "701"), new("Oklahoma City", "OK", "731"), new("Wichita", "KS", "672"),
        new("Kansas City", "MO", "641"), new("Chicago", "IL", "606"), new("Columbus", "OH", "432"),
        new("Philadelphia", "PA", "191"), new("Albany", "NY", "122"), new("Baltimore", "MD", "212"),
        new("Spokane", "WA", "992"), new("Hartford", "CT", "061"), new("Madison", "WI", "537")
    ];

    /// <summary>How many of <see cref="Cities"/>, from the first, are the sunny places half the projects go to.</summary>
    public const int SunnyCities = 8;

    /// <summary>
    /// The weather regions: states that share a day's weather. A storm covers a region, not the country, so the fleet's
    /// middle moves a little on a bad day somewhere and a lot only when several regions are cloudy at once.
    /// </summary>
    private static readonly string[][] Regions =
    [
        ["CA", "OR", "WA"],
        ["HI"],
        ["AZ", "NV", "NM", "UT"],
        ["CO", "ID", "MT", "WY"],
        ["TX", "OK", "KS", "LA", "AR", "MO"],
        ["FL", "GA", "AL", "SC", "NC", "TN", "VA", "MS", "KY"],
        ["MA", "NJ", "NY", "PA", "CT", "MD", "DE", "RI", "VT", "NH", "ME", "DC", "WV"],
        ["MN", "IL", "OH", "WI", "MI", "IN", "IA", "ND", "SD", "NE"]
    ];

    /// <summary>The weather region a state is in, from 1; a state in none has a region of its own.</summary>
    public static int RegionOf(string state)
    {
        var index = Array.FindIndex(Regions, r => r.Contains(state));
        // From the letters themselves, not GetHashCode, which changes from one process to the next: the seeder and the
        // simulator must see the same weather
        return index >= 0 ? index + 1 : 100 + state.Aggregate(0, (n, c) => n * 31 + c) % 100;
    }

    public static readonly string[] BillRanges = ["under100", "100-200", "200-300", "300plus"];
    public static readonly string[] ContactTimes = ["Morning", "Afternoon", "Evening"];
    public static readonly string[] AreaCodes = ["480", "520", "619", "916", "702", "512", "915", "505", "303", "407"];
    public static readonly string[] Inverters = ["Enphase IQ8+", "SolarEdge SE7600H", "SMA Sunny Boy 7.7", "Fronius Primo 8.2"];

    public static readonly string?[] Notes =
    [
        null, null, null, "We'd like to add a battery later.", "The roof was replaced two years ago.",
        "Mostly interested in cutting the summer bills.", "Is there a tax credit we can use?",
        "Please call after 5 pm.", "We also have a detached garage with a south-facing roof."
    ];

    public static readonly string[] CancelReasons =
    [
        "The homeowner decided to wait until next year.",
        "The roof needs replacing first; the customer will come back afterwards.",
        "The HOA refused the permit."
    ];
}
