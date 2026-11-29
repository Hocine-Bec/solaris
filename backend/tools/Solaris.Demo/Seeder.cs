using System.Globalization;
using Application.Common.Security;
using Application.Interfaces.Services;
using Domain.Common;
using Domain.Entities;
using Domain.Enums;
using Infrastructure.Data;
using Solaris.Simulation;

namespace Solaris.Demo;

/// <summary>
/// The demo's records, made as the staff app would have made them over the past year: every lead, conversion, stage,
/// assignment and switch-on goes through the Domain's own methods, so the records hold what the rules allow and
/// nothing else, only dated in the past. Nothing is sent: the outbox gets only two Failed welcome emails, for the
/// Notifications page to show.
/// </summary>
public sealed class Seeder(AppDbContext context, IPasswordHasher hasher, string password, DateTime now)
{
    /// <summary>The public accounts, shown on the site with the demo password.</summary>
    public const string AdminEmail = "demo.admin@example.com", TechnicianEmail = "demo.technician@example.com";

    public const int ActiveCount = 150;

    /// <summary>How many installations wait at each stage of the pipeline, and how many were cancelled and deactivated.</summary>
    public const int AtEachStage = 6, CancelledCount = 6, DeactivatedCount = 4;

    // A fixed seed: the same demo every time, whatever day it is seeded on
    private readonly Random _random = new(2026);
    private readonly HashSet<string> _emails = new(StringComparer.Ordinal);
    private int _people;

    private User _office = null!, _manager = null!;
    private List<User> _technicians = [];

    /// <summary>
    /// What was made. <see cref="Devices"/> are every system that was ever switched on, for their readings; those still
    /// Active (<see cref="StillActive"/>) have a valid key, and go to the simulator's devices file.
    /// </summary>
    public sealed record Result(int Users, int Leads, int Customers, int Installations, IReadOnlyList<DemoDevice> Devices)
    {
        public IReadOnlyList<DemoDevice> StillActive => Devices.Where(d => d.SilentSince is null || d.Silent).ToList();
    }

    public async Task<Result> SeedAsync(CancellationToken cancellationToken)
    {
        var users = Staff();
        context.Users.AddRange(users);
        await context.SaveChangesAsync(cancellationToken);

        var plans = Plans();
        var leads = new List<Lead>();
        var customers = new List<Customer>();
        foreach (var plan in plans)
        {
            leads.Add(plan.Lead);
            if (plan.Customer is { } customer && !customers.Contains(customer))
                customers.Add(customer);
        }
        leads.AddRange(OpenAndClosedLeads());
        context.Leads.AddRange(leads);
        context.Customers.AddRange(customers);
        await context.SaveChangesAsync(cancellationToken);

        // The installations, now that their leads and customers have ids
        var built = plans.Select(Build).ToList();
        var installations = built.Select(b => b.Installation).ToList();
        context.Installations.AddRange(installations);
        foreach (var customer in customers)
            customer.Status = Customer.StatusFor(installations.Where(i => i.CustomerId == customer.Id).Select(i => i.Status).ToList());

        context.OutboxMessages.AddRange(FailedWelcomes(leads));
        await context.SaveChangesAsync(cancellationToken);

        // The devices name their installations by id, known only now
        var devices = built.Where(b => b.Device is not null)
            .Select(b => b.Device! with { InstallationId = b.Installation.Id }).ToList();
        return new Result(users.Count, leads.Count, customers.Count, installations.Count, devices);
    }

    // ---- The staff ----

    private List<User> Staff()
    {
        var joined = now.AddDays(-400);
        User Account(string name, string email, UserRole role, bool active = true) => new()
        {
            Name = name, Email = email, NormalizedEmail = User.NormalizeEmail(email), PasswordHash = hasher.Hash(password),
            Role = role, IsActive = active, CreatedAt = joined
        };

        _office = Account("Alex Morgan", AdminEmail, UserRole.Admin);
        _manager = Account("Priya Shah", "priya.shah@example.com", UserRole.Admin);
        _technicians =
        [
            Account("Jordan Reyes", TechnicianEmail, UserRole.Technician),
            Account("Sam Okafor", "sam.okafor@example.com", UserRole.Technician),
            Account("Lena Fischer", "lena.fischer@example.com", UserRole.Technician),
            Account("Diego Alvarez", "diego.alvarez@example.com", UserRole.Technician),
            Account("Mei Tanaka", "mei.tanaka@example.com", UserRole.Technician),
            Account("Chris Walker", "chris.walker@example.com", UserRole.Technician)
        ];
        // A technician who left: deactivated, so the Users page shows one
        var former = Account("Noah Bennett", "noah.bennett@example.com", UserRole.Technician, active: false);
        return [_office, _manager, .. _technicians, former];
    }

    // ---- What each converted lead becomes ----

    /// <summary>One converted lead and where its installation got to; <see cref="Customer"/> is null until conversion.</summary>
    private sealed record Plan(Lead Lead, Customer? Customer, Catalog.City City, InstallationStatus Reached,
        DateTime ConvertedAt, int Index, InstallationStatus? CancelledAt = null, DateTime? EndedAt = null);

    /// <summary>The days an installation takes from conversion to each stage.</summary>
    private static readonly IReadOnlyDictionary<InstallationStatus, int> DaysTo = new Dictionary<InstallationStatus, int>
    {
        [InstallationStatus.Survey] = 0, [InstallationStatus.Design] = 6, [InstallationStatus.Permits] = 12,
        [InstallationStatus.Installation] = 30, [InstallationStatus.Inspection] = 34, [InstallationStatus.Active] = 38
    };

    private List<Plan> Plans()
    {
        var plans = new List<Plan>();
        var index = 0;

        // Switched on over the past year, spread evenly, the oldest 360 days ago and the newest a fortnight ago
        for (var n = 0; n < ActiveCount; n++)
        {
            var activated = Day(15 + (ActiveCount - 1 - n) * 345 / (ActiveCount - 1));
            plans.Add(Converted(CityFor(index), InstallationStatus.Active, activated.AddDays(-DaysTo[InstallationStatus.Active]), index++));
        }

        // Switched on and later deactivated: a sold house, a system removed
        foreach (var (on, off) in new[] { (300, 75), (240, 40), (330, 160), (200, 20) })
            plans.Add(Converted(CityFor(index), InstallationStatus.Deactivated, Day(on + DaysTo[InstallationStatus.Active]), index++,
                endedAt: Day(off)));

        // Some at each stage of the pipeline, reached in the past fortnight
        foreach (var stage in new[] { InstallationStatus.Survey, InstallationStatus.Design, InstallationStatus.Permits,
                     InstallationStatus.Installation, InstallationStatus.Inspection })
            for (var k = 0; k < AtEachStage; k++)
                plans.Add(Converted(CityFor(index), stage, Day(DaysTo[stage] + 2 + k * 2), index++));

        // Cancelled along the way, each with its reason
        foreach (var (stage, daysAgo) in new[]
                 {
                     (InstallationStatus.Survey, 150), (InstallationStatus.Design, 90), (InstallationStatus.Permits, 50),
                     (InstallationStatus.Survey, 210), (InstallationStatus.Design, 120), (InstallationStatus.Permits, 25)
                 })
            plans.Add(Converted(CityFor(index), InstallationStatus.Cancelled, Day(daysAgo + DaysTo[stage] + 3), index++,
                cancelledAt: stage, endedAt: Day(daysAgo)));

        // A returning customer: one of the first systems' owners, now adding their shop's roof
        var returning = plans[2];
        var shop = NewLead(returning.Lead.FirstName, returning.Lead.LastName, returning.Lead.Email, CityFor(index), Day(12),
            PropertyType.Commercial);
        Must(shop.TryMoveTo(LeadStatus.Contacted, Day(11)));
        Must(shop.TryMoveTo(LeadStatus.Converted, Day(9)));
        shop.Customer = returning.Customer;
        plans.Add(new Plan(shop, returning.Customer, CityFor(index), InstallationStatus.Survey, Day(9), index));
        return plans;
    }

    /// <summary>A lead taken to its conversion: created, contacted, converted into a new customer.</summary>
    private Plan Converted(Catalog.City city, InstallationStatus reached, DateTime convertedAt, int index,
        InstallationStatus? cancelledAt = null, DateTime? endedAt = null)
    {
        var (first, last, email) = Person();
        var lead = NewLead(first, last, email, city, convertedAt.AddDays(-4 - _random.Next(0, 6)), PropertyType.House);
        Must(lead.TryMoveTo(LeadStatus.Contacted, convertedAt.AddDays(-3)));
        Must(lead.TryMoveTo(LeadStatus.Converted, convertedAt));
        var customer = Customer.FromLead(lead, convertedAt);
        customer.ContactAddressId = null;
        customer.ContactAddress = lead.Address;
        lead.Customer = customer;
        return new Plan(lead, customer, city, reached, convertedAt, index, cancelledAt, endedAt);
    }

    /// <summary>The installation a plan describes, moved through its stages on its dates by the office and the crew.</summary>
    private (Installation Installation, DemoDevice? Device) Build(Plan plan)
    {
        var t0 = plan.ConvertedAt;
        var actor = plan.Index % 3 == 0 ? _manager : _office;
        var zone = plan.City.TimeZone ?? UsTimeZones.ProposedFor(plan.City.State);
        var installation = Installation.ForConvertedLead(plan.Lead, plan.Customer!.Id, UsTimeZones.ProposedFor(plan.City.State),
            actor.Id, t0);
        var target = plan.CancelledAt ?? (plan.Reached is InstallationStatus.Deactivated ? InstallationStatus.Active : plan.Reached);
        var crew = Crew(plan.Index);

        Must(installation.Assign(crew.Surveyor, AssignmentRole.Surveyor, actor.Id, t0.AddHours(3)));
        if (zone != installation.TimeZone)
            Must(installation.SetTimeZone(zone));

        var size = Math.Round(5m + (decimal)_random.NextDouble() * 7m, 1);
        var reachedEnd = target switch
        {
            InstallationStatus.Survey => false,
            _ => Advance(installation, target, t0, actor, crew, size, plan.Index)
        };

        // Switched on: its key, and the device whose readings it has. A deactivated system's readings stop at its
        // deactivation, and its key goes with it; the silent one's stop three days ago, its key still valid.
        DemoDevice? device = null;
        if (reachedEnd)
        {
            var activatedAt = installation.ActivatedAt!.Value;
            var key = DeviceKeys.Create();
            Must(installation.SetDeviceKey(key.Prefix, key.Hash, activatedAt));
            DateTime? stopped = SilentFor.TryGetValue(plan.Index, out var silentDays) ? now.AddDays(-silentDays) : null;
            if (plan.Reached == InstallationStatus.Deactivated)
            {
                Must(installation.Deactivate("The system was removed when the house was sold.", actor.Id, plan.EndedAt!.Value));
                stopped = plan.EndedAt;
            }
            device = new DemoDevice(0, key.Text, size, plan.City.State, zone, ConditionOf(plan.Index), activatedAt, stopped,
                Silent: SilentFor.ContainsKey(plan.Index));
        }

        if (plan.CancelledAt is not null)
            Must(installation.Cancel(Catalog.CancelReasons[plan.Index % Catalog.CancelReasons.Length], actor.Id, plan.EndedAt!.Value));
        return (installation, device);
    }

    /// <summary>
    /// Every stage after Survey up to <paramref name="target"/>, with the work each needs; returns whether it got to
    /// Active. At the stage it stops at, the work is part done, as a pipeline's would be.
    /// </summary>
    private bool Advance(Installation installation, InstallationStatus target, DateTime t0, User actor,
        (User Surveyor, User[] Installers, User Inspector) crew, decimal size, int index)
    {
        var survey = installation.Assignments.Single(a => a.Role == AssignmentRole.Surveyor);
        Must(installation.Complete(survey, crew.Surveyor.Id, t0.AddDays(DaysTo[InstallationStatus.Design]).AddHours(-2)));
        Must(installation.TryMoveTo(InstallationStatus.Design, actor.Id, t0.AddDays(DaysTo[InstallationStatus.Design])));
        if (target == InstallationStatus.Design)
        {
            if (index % 3 == 0)
                Must(installation.RecordDesign(size, PanelsFor(size), Inverter(index)));
            return false;
        }

        Must(installation.RecordDesign(size, PanelsFor(size), Inverter(index)));
        var permits = t0.AddDays(DaysTo[InstallationStatus.Permits]);
        Must(installation.TryMoveTo(InstallationStatus.Permits, actor.Id, permits));
        if (target == InstallationStatus.Permits)
        {
            if (index % 3 == 1)
                Must(installation.Assign(crew.Installers[0], AssignmentRole.Installer, actor.Id, permits.AddHours(4)));
            return false;
        }

        foreach (var installer in crew.Installers)
            Must(installation.Assign(installer, AssignmentRole.Installer, actor.Id, permits.AddDays(2)));
        var build = t0.AddDays(DaysTo[InstallationStatus.Installation]);
        Must(installation.TryMoveTo(InstallationStatus.Installation, actor.Id, build));
        var installers = installation.Assignments.Where(a => a.Role == AssignmentRole.Installer).ToList();
        if (target == InstallationStatus.Installation)
        {
            if (index % 3 != 2)
                Must(installation.Complete(installers[0], installers[0].TechnicianId, build.AddDays(1)));
            return false;
        }

        var inspection = t0.AddDays(DaysTo[InstallationStatus.Inspection]);
        foreach (var installer in installers)
            Must(installation.Complete(installer, installer.TechnicianId, inspection.AddHours(-3)));
        Must(installation.TryMoveTo(InstallationStatus.Inspection, actor.Id, inspection));
        Must(installation.Assign(crew.Inspector, AssignmentRole.Inspector, actor.Id, inspection.AddHours(2)));
        if (target == InstallationStatus.Inspection)
            return false;

        var on = t0.AddDays(DaysTo[InstallationStatus.Active]);
        var inspector = installation.Assignments.Single(a => a.Role == AssignmentRole.Inspector);
        Must(installation.Complete(inspector, crew.Inspector.Id, on.AddHours(-2)));
        Must(installation.TryMoveTo(InstallationStatus.Active, actor.Id, on));
        return true;
    }

    /// <summary>
    /// Who works on it. The public technician is surveyor on every third job and inspector on the next, so their My
    /// work always has something open.
    /// </summary>
    private (User Surveyor, User[] Installers, User Inspector) Crew(int index)
    {
        User Tech(int k) => _technicians[(index + k) % _technicians.Count];
        var surveyor = index % 3 == 0 ? _technicians[0] : Tech(1);
        var inspector = index % 3 == 1 ? _technicians[0] : Tech(4);
        return (surveyor, [Tech(2), Tech(3)], inspector);
    }

    // ---- The leads that didn't convert ----

    private IEnumerable<Lead> OpenAndClosedLeads()
    {
        // New: the past fortnight, a few a day at most
        for (var n = 0; n < 16; n++)
            yield return NewPersonLead(CityFor(300 + n), Day(n * 13 / 16 + (n < 2 ? 0 : 1)).AddHours(-_random.Next(0, 8)));
        // Contacted: waiting on the homeowner
        for (var n = 0; n < 14; n++)
        {
            var lead = NewPersonLead(CityFor(320 + n), Day(4 + n * 2));
            Must(lead.TryMoveTo(LeadStatus.Contacted, Day(3 + n * 2)));
            yield return lead;
        }
        // Disqualified: renters, an unsuitable roof
        for (var n = 0; n < 10; n++)
        {
            var lead = NewPersonLead(CityFor(340 + n), Day(30 + n * 32));
            if (n % 2 == 0)
                Must(lead.TryMoveTo(LeadStatus.Contacted, Day(29 + n * 32)));
            Must(lead.TryMoveTo(LeadStatus.Disqualified, Day(27 + n * 32)));
            yield return lead;
        }
        // Lost: went with someone else, or stopped answering
        for (var n = 0; n < 10; n++)
        {
            var lead = NewPersonLead(CityFor(360 + n), Day(45 + n * 30));
            Must(lead.TryMoveTo(LeadStatus.Contacted, Day(44 + n * 30)));
            Must(lead.TryMoveTo(LeadStatus.Lost, Day(30 + n * 30)));
            yield return lead;
        }
    }

    /// <summary>
    /// Two welcome emails the mail server never took, Failed after their 24 hours: what the Notifications page is for
    /// (FR-N2). Their leads are New and their addresses at example.com, so a retry reaches nobody.
    /// </summary>
    private IEnumerable<OutboxMessage> FailedWelcomes(IReadOnlyList<Lead> leads)
    {
        foreach (var lead in leads.Where(l => l.Status == LeadStatus.New && l.CreatedAt < now.AddDays(-2)).Take(2))
        {
            var message = OutboxMessage.ForLead(lead, OutboxMessageType.LeadWelcome, lead.CreatedAt);
            var attempt = lead.CreatedAt;
            while (message.Status == OutboxMessageStatus.Pending)
            {
                message.RecordFailure("The mail server smtp.gmail.com:587 can't be reached.", attempt);
                attempt = message.NextAttemptAt;
            }
            yield return message;
        }
    }

    // ---- Making people and places ----

    private Lead NewPersonLead(Catalog.City city, DateTime createdAt)
    {
        var (first, last, email) = Person();
        return NewLead(first, last, email, city, createdAt, _random.Next(0, 10) == 0 ? PropertyType.Commercial : PropertyType.House);
    }

    private Lead NewLead(string first, string last, string email, Catalog.City city, DateTime createdAt, PropertyType type)
    {
        var address = new Address
        {
            Street = $"{_random.Next(100, 9900)} {Pick(Catalog.Streets)}",
            City = city.Name,
            State = city.State,
            ZipCode = city.ZipPrefix + _random.Next(0, 100).ToString("00", CultureInfo.InvariantCulture),
            Country = "US"
        };
        address.UniqueAddressHash = Address.BuildHash(address.Street, address.City, address.State, address.ZipCode, address.Country);
        return new Lead
        {
            FirstName = first, LastName = last, Email = email, NormalizedEmail = Emails.Normalize(email),
            PhoneNumber = $"+1 {Pick(Catalog.AreaCodes)} 555 01{_random.Next(0, 100):00}",
            Address = address, PropertyType = type, IsPropertyOwner = true, Status = LeadStatus.New, CreatedAt = createdAt,
            MonthlyBillRange = Pick(Catalog.BillRanges), BestTimeToContact = Pick(Catalog.ContactTimes),
            Notes = Pick(Catalog.Notes)
        };
    }

    /// <summary>A new person, never one already used: names walk the lists so they don't repeat.</summary>
    private (string First, string Last, string Email) Person()
    {
        var n = _people++;
        var first = Catalog.FirstNames[n % Catalog.FirstNames.Length];
        var last = Catalog.LastNames[(n * 7 + n / Catalog.FirstNames.Length) % Catalog.LastNames.Length];
        var email = $"{first}.{last}@example.com".ToLowerInvariant();
        for (var k = 2; !_emails.Add(email); k++)
            email = $"{first}.{last}{k}@example.com".ToLowerInvariant();
        return (first, last, email);
    }

    /// <summary>Half the projects in the sunniest cities, the rest across the country.</summary>
    private static Catalog.City CityFor(int index) =>
        index % 2 == 0 ? Catalog.Cities[index / 2 % Catalog.SunnyCities] : Catalog.Cities[index / 2 % Catalog.Cities.Length];

    /// <summary>
    /// The conditions the fleet's view shows: most systems healthy, about one in twelve degraded or failing, spread over
    /// the year's switch-ons so old and new systems both have faults.
    /// </summary>
    private static SystemCondition ConditionOf(int index) => index switch
    {
        3 or 17 or 29 or 46 or 63 or 81 or 102 or 118 or 137 => SystemCondition.Degraded,
        11 or 33 or 74 or 125 => SystemCondition.Failing,
        _ => SystemCondition.Healthy
    };

    /// <summary>The systems that stopped reporting, and how many days ago: Offline on the fleet's view.</summary>
    private static readonly IReadOnlyDictionary<int, int> SilentFor = new Dictionary<int, int> { [7] = 3, [88] = 9 };

    private static int PanelsFor(decimal sizeKw) => (int)Math.Ceiling(sizeKw * 1000m / 410m);

    private static string Inverter(int index) => Catalog.Inverters[index % Catalog.Inverters.Length];

    /// <summary><paramref name="daysAgo"/> days before now, during a US working day (15:00 UTC), never in the future.</summary>
    private DateTime Day(int daysAgo)
    {
        var at = now.Date.AddDays(-daysAgo).AddHours(15).AddMinutes(_random.Next(0, 180));
        return at < now ? at : now.AddMinutes(-30);
    }

    private T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];

    private static void Must(bool moved)
    {
        if (!moved)
            throw new InvalidOperationException("A lead's move the demo relies on was refused (BR-L2).");
    }

    private static void Must(Refusal? refusal)
    {
        if (refusal is not null)
            throw new InvalidOperationException($"A change the demo relies on was refused: {refusal.Message}");
    }
}
