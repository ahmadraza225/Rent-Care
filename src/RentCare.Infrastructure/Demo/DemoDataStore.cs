using System.Text;
using RentCare.Domain.Entities;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.Demo;

/// <summary>
/// In-memory demonstration dataset. NOT persistent: everything resets when the process restarts.
/// It exists so the UI and workflow can be demonstrated before Supabase is connected.
/// All records are fictional and marked as demo data in the UI.
/// </summary>
public sealed class DemoDataStore
{
    /// <summary>Password of every sample account.</summary>
    public const string DemoPassword = "111111";
    public const string OwnerEmail = "ahmedraza225@gmail.com";
    public const string OwnerTenantEmail = "usman@gmail.com";
    public const string ManagerEmail = "sarah.mitchell@rentcare.demo";
    public const string TenantEmail = "emma.clarke@rentcare.demo";
    public const string WorkerEmail = "james.carter@rentcare.demo";

    public object Sync { get; } = new();

    public List<User> Users { get; } = new();
    public List<Property> Properties { get; } = new();
    public List<Unit> Units { get; } = new();
    public List<Tenant> Tenants { get; } = new();
    public List<Tenancy> Tenancies { get; } = new();
    public List<Worker> Workers { get; } = new();
    public List<MaintenanceRequest> Requests { get; } = new();
    public List<WorkOrder> WorkOrders { get; } = new();
    public List<RequestAttachment> Attachments { get; } = new();
    public List<Notification> Notifications { get; } = new();
    public List<PropertyNotice> Notices { get; } = new();
    public List<Document> Documents { get; } = new();
    public List<AuditLog> AuditLogs { get; } = new();

    /// <summary>Invitation codes accepted by the demo registration screen.</summary>
    public Dictionary<string, (UserRole Role, Guid? UnitId)> InviteCodes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Passwords of accounts created through demo registration (seeded accounts use <see cref="DemoPassword"/>).</summary>
    public Dictionary<string, string> RegisteredPasswords { get; } = new(StringComparer.OrdinalIgnoreCase);

    public User? ValidateCredentials(string email, string password)
    {
        var user = Users.FirstOrDefault(u => u.IsActive && string.Equals(u.Email, email.Trim(), StringComparison.OrdinalIgnoreCase));
        if (user is null) return null;
        var expected = RegisteredPasswords.TryGetValue(user.Email, out var p) ? p : DemoPassword;
        return expected == password ? user : null;
    }

    private int _referenceSeq = 1000;
    private readonly DateTimeOffset _now;

    public DemoDataStore() : this(DateTimeOffset.UtcNow) { }

    public DemoDataStore(DateTimeOffset now)
    {
        _now = now;
        Seed();
    }

    private DemoDataStore(bool seed)
    {
        _now = DateTimeOffset.UtcNow;
        if (seed) Seed();
    }

    /// <summary>A store without demo data. The API fills it from Supabase PostgreSQL.</summary>
    public static DemoDataStore CreateEmpty() => new(seed: false);

    /// <summary>Continues RC-#### numbering after the highest reference already in the database.</summary>
    public void ContinueReferencesAfter(int last) => _referenceSeq = Math.Max(1000, last);

    public string NextReference() => $"RC-{Interlocked.Increment(ref _referenceSeq)}";

    public static Guid IdFor(string key)
    {
        // Deterministic 128-bit FNV-1a (MD5 is unavailable in Blazor WebAssembly).
        var bytes = Encoding.UTF8.GetBytes("rentcare-demo:" + key);
        ulong h1 = 14695981039346656037UL, h2 = 1099511628211UL ^ 0x9E3779B97F4A7C15UL;
        foreach (var b in bytes)
        {
            h1 = (h1 ^ b) * 1099511628211UL;
            h2 = (h2 ^ b) * 0x100000001B3UL + 0x9E3779B97F4A7C15UL;
        }
        var result = new byte[16];
        BitConverter.GetBytes(h1).CopyTo(result, 0);
        BitConverter.GetBytes(h2).CopyTo(result, 8);
        return new Guid(result);
    }

    // ───────────── Lookups ─────────────
    public User UserById(Guid id) => Users.First(u => u.Id == id);
    public Tenant? TenantByUser(Guid userId) => Tenants.FirstOrDefault(t => t.UserId == userId);
    public Worker? WorkerByUser(Guid userId) => Workers.FirstOrDefault(w => w.UserId == userId);
    public Tenancy? ActiveTenancy(Guid tenantId) =>
        Tenancies.Where(t => t.TenantId == tenantId && t.IsActive).OrderByDescending(t => t.StartDate).FirstOrDefault();
    public Tenancy? ActiveTenancyForUnit(Guid unitId) =>
        Tenancies.Where(t => t.UnitId == unitId && t.IsActive).OrderByDescending(t => t.StartDate).FirstOrDefault();
    public WorkOrder? WorkOrderFor(Guid requestId) =>
        WorkOrders.Where(w => w.MaintenanceRequestId == requestId).OrderByDescending(w => w.CreatedAt).FirstOrDefault();

    /// <summary>Homes a new tenant can choose on the sign-up page.</summary>
    public IReadOnlyList<Application.Contracts.AvailableHomeDto> AvailableHomes() =>
        (from u in Units
         where u.Status == UnitStatus.Vacant && ActiveTenancyForUnit(u.Id) is null
         join p in Properties on u.PropertyId equals p.Id
         orderby p.Name, u.UnitNumber
         select new Application.Contracts.AvailableHomeDto(u.Id, p.Name, p.City, u.UnitNumber, u.Bedrooms, u.MonthlyRent)).ToList();

    public void Audit(Guid? userId, string action, string entityType, Guid? entityId, string? details = null) =>
        AuditLogs.Add(new AuditLog { UserId = userId, Action = action, EntityType = entityType, EntityId = entityId, Details = details });

    public Notification Notify(Guid userId, NotificationType type, string title, string message, Guid? requestId, DateTimeOffset? at = null, bool read = false)
    {
        var n = new Notification
        {
            UserId = userId, Type = type, Title = title, Message = message, MaintenanceRequestId = requestId,
            CreatedAt = at ?? DateTimeOffset.UtcNow, IsRead = read, ReadAt = read ? at : null
        };
        Notifications.Add(n);
        return n;
    }

    // ───────────── Seed ─────────────
    private void Seed()
    {
        var rng = new Random(2026);

        // Staff
        var manager = AddUser("sarah", "Sarah Mitchell", ManagerEmail, "+44 161 555 0142", UserRole.Manager, daysAgo: 900);
        AddUser("daniel", "Daniel Okafor", "daniel.okafor@rentcare.demo", "+44 161 555 0177", UserRole.Admin, daysAgo: 1200);

        // Properties
        var props = new[]
        {
            AddProperty("hbr", "Harbour View Residences", "HBR", "14 Quayside Road", "Manchester", "M3 4QP", PropertyType.ApartmentBuilding, 2016,
                "Eight-storey riverside apartment block with concierge, bike store and underground parking.", floors: 6, perFloor: 4, rng, manager.Id),
            AddProperty("elm", "Elmwood Court", "ELM", "7 Elmwood Avenue", "Leeds", "LS6 2BE", PropertyType.Townhouse, 1998,
                "Sixteen family townhouses arranged around a shared courtyard garden.", floors: 2, perFloor: 8, rng, manager.Id),
            AddProperty("fdy", "The Foundry Lofts", "FDY", "52 Kelham Street", "Sheffield", "S3 8RY", PropertyType.MixedUse, 1904,
                "Converted Victorian steelworks with ground-floor retail and loft apartments above.", floors: 5, perFloor: 4, rng, manager.Id),
            AddProperty("wbg", "Westbrook Gardens", "WBG", "3 Westbrook Lane", "Birmingham", "B15 2TT", PropertyType.StudentHousing, 2021,
                "Purpose-built student accommodation close to the university campus.", floors: 3, perFloor: 4, rng, manager.Id),
        };

        // Tenants
        string[] first = ["Oliver", "Amelia", "Noah", "Isla", "Leo", "Ava", "Arthur", "Mia", "Muhammad", "Ivy", "Harry", "Freya", "Oscar", "Lily", "George",
            "Sophia", "Theo", "Grace", "Jack", "Chloe", "Ethan", "Zara", "Samuel", "Hannah", "Adam", "Ruby", "Yusuf", "Evie", "Lucas", "Maya",
            "Daniel", "Aria", "Kai", "Nina", "Ravi", "Elena", "Owen", "Layla", "Finn", "Sofia", "Hugo", "Alice", "Ibrahim", "Erin", "Callum", "Poppy",
            "Rohan", "Holly", "Felix", "Leah", "Tariq", "Megan", "Aidan", "Fatima", "Rory"];
        string[] last = ["Turner", "Patel", "Walsh", "Hughes", "Khan", "Murphy", "Bennett", "Ali", "Reid", "Lloyd", "Fraser", "Begum", "Price", "Nolan",
            "Shaw", "Ahmed", "Doyle", "Kaur", "Young", "Barker", "Iqbal", "Moss", "Rahman", "Hart", "Byrne", "Singh", "Cole", "Mensah", "Ford", "Evans"];

        var emma = AddTenant("emma", "Emma Clarke", TenantEmail, "+44 7700 900412", props[0].Units.First(u => u.UnitNumber == "4B"), rng, monthsAgo: 14);
        int idx = 0;
        foreach (var unit in Units.Where(u => u.Status == UnitStatus.Occupied && ActiveTenancyForUnit(u.Id) is null).ToList())
        {
            var name = $"{first[idx % first.Length]} {last[(idx * 7) % last.Length]}";
            var email = $"{name.ToLowerInvariant().Replace(' ', '.')}{(idx >= first.Length ? idx.ToString() : "")}@example.com";
            AddTenant($"t{idx}", name, email, $"+44 7700 9{rng.Next(10000, 99999)}", unit, rng, monthsAgo: rng.Next(2, 40));
            idx++;
        }

        // A past tenancy on Emma's unit to demonstrate tenancy history
        var formerUser = AddUser("former", "Marcus Webb", "marcus.webb@example.com", "+44 7700 900111", UserRole.Tenant, daysAgo: 1400);
        var formerTenant = new Tenant { Id = IdFor("tenant:former"), UserId = formerUser.Id, CreatedAt = formerUser.CreatedAt };
        Tenants.Add(formerTenant);
        Tenancies.Add(new Tenancy
        {
            TenantId = formerTenant.Id, UnitId = emma.ActiveTenancy!.UnitId,
            StartDate = DateOnly.FromDateTime(_now.AddMonths(-40).Date), EndDate = DateOnly.FromDateTime(_now.AddMonths(-15).Date),
            MonthlyRent = 1095, Deposit = 1260
        });

        // Workers
        var james = AddWorker("james", "James Carter", WorkerEmail, "+44 7700 900801", "Carter & Sons Plumbing", [MaintenanceCategory.Plumbing, MaintenanceCategory.Heating], 42, 4.9, WorkerAvailability.Available);
        var priya = AddWorker("priya", "Priya Shah", "priya.shah@rentcare.demo", "+44 7700 900802", "Brightline Electrical", [MaintenanceCategory.Electrical], 48, 4.8, WorkerAvailability.Busy);
        var tom = AddWorker("tom", "Tom Reilly", "tom.reilly@rentcare.demo", "+44 7700 900803", "Northern Climate Services", [MaintenanceCategory.AirConditioning, MaintenanceCategory.Heating], 45, 4.6, WorkerAvailability.Available);
        var aisha = AddWorker("aisha", "Aisha Bello", "aisha.bello@rentcare.demo", "+44 7700 900804", null, [MaintenanceCategory.Appliances, MaintenanceCategory.Electrical], 38, 4.7, WorkerAvailability.Available);
        var marek = AddWorker("marek", "Marek Nowak", "marek.nowak@rentcare.demo", "+44 7700 900805", "Nowak Building & Repairs", [MaintenanceCategory.StructuralDamage, MaintenanceCategory.Other], 40, 4.5, WorkerAvailability.Available);
        var grace = AddWorker("grace", "Grace Lin", "grace.lin@rentcare.demo", "+44 7700 900806", "Spotless Facilities", [MaintenanceCategory.Cleaning], 24, 4.9, WorkerAvailability.OffDuty);
        var ben = AddWorker("ben", "Ben Hughes", "ben.hughes@rentcare.demo", "+44 7700 900807", "Guardian Pest Solutions", [MaintenanceCategory.PestControl], 55, 4.4, WorkerAvailability.Available);
        var luis = AddWorker("luis", "Luis Ortega", "luis.ortega@rentcare.demo", "+44 7700 900808", null, [MaintenanceCategory.Plumbing, MaintenanceCategory.Appliances], 36, 4.6, WorkerAvailability.Busy);

        // Maintenance requests — each walks the real workflow so history/timelines are consistent
        var tenants = Tenants.Where(t => ActiveTenancy(t.Id) is not null).ToList();
        Tenant T(int i) => tenants[i % tenants.Count];

        // Emma's requests (the main demo tenant)
        SeedRequest(emma, "Leaking pipe under bathroom sink", "Water is dripping steadily from the pipe joint under the bathroom basin. I've put a bowl underneath but the cabinet floor is already damp and starting to swell.",
            MaintenanceCategory.Plumbing, Priority.High, RequestStatus.Submitted, hoursAgo: 2, null, "Key with concierge. Small dog at home, friendly.", photos: 2);
        SeedRequest(emma, "Kitchen extractor fan not working", "The cooker hood fan and light stopped working completely. The switch clicks but nothing happens. Breaker has not tripped.",
            MaintenanceCategory.Appliances, Priority.Medium, RequestStatus.InProgress, hoursAgo: 52, aisha, "Weekday mornings preferred.", photos: 1);
        SeedRequest(emma, "Bedroom radiator stays cold", "Radiator in the main bedroom stays cold even with the heating on full. The other radiators work.",
            MaintenanceCategory.Heating, Priority.Medium, RequestStatus.Approved, hoursAgo: 24 * 38, james, null, photos: 1);
        SeedRequest(emma, "Balcony door seal letting in draught", "The rubber seal on the balcony door has come loose along the bottom edge.",
            MaintenanceCategory.StructuralDamage, Priority.Low, RequestStatus.Approved, hoursAgo: 24 * 96, marek, null, photos: 0);

        // James Carter's queue (main demo worker)
        SeedRequest(T(3), "No hot water in the flat", "Boiler display shows fault F28 and there's been no hot water since this morning.",
            MaintenanceCategory.Heating, Priority.Emergency, RequestStatus.Assigned, hoursAgo: 3, james, "Tenant working from home all day.", photos: 1, scheduleInHours: 2);
        SeedRequest(T(8), "Toilet cistern keeps running", "The toilet keeps refilling every few minutes and you can hear water running constantly.",
            MaintenanceCategory.Plumbing, Priority.Medium, RequestStatus.Accepted, hoursAgo: 28, james, "Please call 30 minutes before arriving.", photos: 1, scheduleInHours: 5);
        SeedRequest(T(12), "Blocked shower drain", "Shower tray takes over ten minutes to drain and there is a bad smell.",
            MaintenanceCategory.Plumbing, Priority.Medium, RequestStatus.InProgress, hoursAgo: 30, james, null, photos: 2, scheduleInHours: -1);
        SeedRequest(T(15), "Low water pressure in kitchen tap", "Cold tap in the kitchen only trickles; bathroom taps are fine.",
            MaintenanceCategory.Plumbing, Priority.Low, RequestStatus.Assigned, hoursAgo: 20, james, null, photos: 0, scheduleInHours: 26);
        SeedRequest(T(5), "Radiator valve leaking", "Small puddle forming under the living room radiator valve.",
            MaintenanceCategory.Heating, Priority.High, RequestStatus.Completed, hoursAgo: 60, james, null, photos: 1);
        SeedRequest(T(21), "Washing machine supply hose split", "Hose behind the washing machine split and flooded the utility cupboard. Water now turned off.",
            MaintenanceCategory.Plumbing, Priority.High, RequestStatus.Approved, hoursAgo: 24 * 9, james, null, photos: 2);
        SeedRequest(T(27), "Thermostat not responding", "Wall thermostat screen is blank after the power cut.",
            MaintenanceCategory.Heating, Priority.Medium, RequestStatus.Approved, hoursAgo: 24 * 17, james, null, photos: 0);
        SeedRequest(T(33), "Dripping bath tap", "Hot tap on the bath drips constantly even when fully closed.",
            MaintenanceCategory.Plumbing, Priority.Low, RequestStatus.Approved, hoursAgo: 24 * 26, james, null, photos: 1);
        SeedRequest(T(36), "Kitchen sink waste leaking", "Water leaks from the waste trap whenever the sink drains.",
            MaintenanceCategory.Plumbing, Priority.Medium, RequestStatus.Reopened, hoursAgo: 24 * 6, james, null, photos: 1);

        // Wider portfolio
        SeedRequest(T(1), "Hallway lights flickering", "Ceiling lights in the communal hallway outside our flat flicker constantly in the evening.",
            MaintenanceCategory.Electrical, Priority.Medium, RequestStatus.UnderReview, hoursAgo: 9, null, null, photos: 1);
        SeedRequest(T(2), "Mould on bathroom ceiling", "Black mould spreading above the shower despite regular cleaning and ventilation.",
            MaintenanceCategory.StructuralDamage, Priority.High, RequestStatus.Submitted, hoursAgo: 6, null, null, photos: 2);
        SeedRequest(T(4), "Sparking plug socket in lounge", "There was a spark and a burning smell when plugging in the lamp. We've stopped using the socket.",
            MaintenanceCategory.Electrical, Priority.Emergency, RequestStatus.Accepted, hoursAgo: 4, priya, "Socket is taped off. Call on arrival.", photos: 1, scheduleInHours: 1);
        SeedRequest(T(6), "Air conditioning unit dripping", "The wall-mounted AC unit in the bedroom drips water onto the floor when running.",
            MaintenanceCategory.AirConditioning, Priority.Medium, RequestStatus.Assigned, hoursAgo: 22, tom, null, photos: 1, scheduleInHours: 30);
        SeedRequest(T(7), "Mice droppings in kitchen", "Found droppings in the cupboard under the sink and behind the fridge.",
            MaintenanceCategory.PestControl, Priority.High, RequestStatus.InProgress, hoursAgo: 40, ben, null, photos: 1, scheduleInHours: -3);
        SeedRequest(T(9), "Oven not heating", "Oven fan runs but it does not heat up at all. Hob works fine.",
            MaintenanceCategory.Appliances, Priority.Medium, RequestStatus.Completed, hoursAgo: 75, luis, null, photos: 0);
        SeedRequest(T(10), "Crack in living room wall", "Diagonal crack appeared above the doorframe and seems to be getting longer.",
            MaintenanceCategory.StructuralDamage, Priority.High, RequestStatus.UnderReview, hoursAgo: 30, null, null, photos: 2);
        SeedRequest(T(11), "Stairwell needs deep clean", "Spilled paint and mud on the stairs between floors 2 and 3 after a move-out.",
            MaintenanceCategory.Cleaning, Priority.Low, RequestStatus.Submitted, hoursAgo: 12, null, null, photos: 1);
        SeedRequest(T(13), "Fridge freezer making loud noise", "Loud buzzing and rattling from the back of the fridge freezer, especially at night.",
            MaintenanceCategory.Appliances, Priority.Low, RequestStatus.Accepted, hoursAgo: 50, aisha, null, photos: 0, scheduleInHours: 48);
        SeedRequest(T(14), "Heating timer reset", "Heating comes on at 3am since the clocks changed.",
            MaintenanceCategory.Heating, Priority.Low, RequestStatus.Rejected, hoursAgo: 24 * 4, null, null, photos: 0);
        SeedRequest(T(16), "Window will not close fully", "Bedroom window catch is broken and the window won't lock.",
            MaintenanceCategory.StructuralDamage, Priority.High, RequestStatus.InProgress, hoursAgo: 46, marek, null, photos: 1, scheduleInHours: -2);
        SeedRequest(T(17), "Wasps nest under eaves", "Large wasp nest forming above the back door.",
            MaintenanceCategory.PestControl, Priority.Medium, RequestStatus.Approved, hoursAgo: 24 * 12, ben, null, photos: 1);
        SeedRequest(T(18), "Bathroom extractor fan noisy", "Extractor fan grinds loudly and barely moves air.",
            MaintenanceCategory.Electrical, Priority.Low, RequestStatus.Approved, hoursAgo: 24 * 21, priya, null, photos: 0);
        SeedRequest(T(19), "AC not cooling server room", "Comms room AC unit in the retail area is blowing warm air.",
            MaintenanceCategory.AirConditioning, Priority.High, RequestStatus.Approved, hoursAgo: 24 * 15, tom, null, photos: 0);
        SeedRequest(T(20), "Front door intercom dead", "Intercom handset shows no power and visitors can't buzz in.",
            MaintenanceCategory.Electrical, Priority.Medium, RequestStatus.Completed, hoursAgo: 70, priya, null, photos: 1);
        SeedRequest(T(22), "Dishwasher won't drain", "Standing water left at the bottom after every cycle.",
            MaintenanceCategory.Appliances, Priority.Medium, RequestStatus.Approved, hoursAgo: 24 * 33, luis, null, photos: 0);
        SeedRequest(T(23), "End-of-tenancy clean, unit 2C", "Deep clean required before new tenant moves in on Friday.",
            MaintenanceCategory.Cleaning, Priority.Medium, RequestStatus.Approved, hoursAgo: 24 * 44, grace, null, photos: 0);
        SeedRequest(T(24), "Damp patch behind wardrobe", "Damp smell and wet patch on the external wall behind the wardrobe.",
            MaintenanceCategory.StructuralDamage, Priority.Medium, RequestStatus.Assigned, hoursAgo: 18, marek, null, photos: 1, scheduleInHours: 44);
        SeedRequest(T(25), "Smoke alarm chirping", "Smoke alarm in hallway chirps every 40 seconds.",
            MaintenanceCategory.Electrical, Priority.High, RequestStatus.Approved, hoursAgo: 24 * 52, priya, null, photos: 0);
        SeedRequest(T(26), "Shared laundry dryer broken", "Dryer 2 in the basement laundry takes coins but doesn't start.",
            MaintenanceCategory.Appliances, Priority.Low, RequestStatus.UnderReview, hoursAgo: 26, null, null, photos: 0);
        SeedRequest(T(28), "Garden gate hinge broken", "Courtyard gate has dropped and drags on the ground.",
            MaintenanceCategory.Other, Priority.Low, RequestStatus.Approved, hoursAgo: 24 * 63, marek, null, photos: 0);
        SeedRequest(T(29), "Boiler pressure dropping", "Boiler pressure falls below 0.5 bar every two days.",
            MaintenanceCategory.Heating, Priority.High, RequestStatus.Approved, hoursAgo: 24 * 70, tom, null, photos: 0);
        SeedRequest(T(30), "Cockroaches in bin store", "Cockroaches seen in the bin store and ground floor corridor.",
            MaintenanceCategory.PestControl, Priority.High, RequestStatus.Approved, hoursAgo: 24 * 80, ben, null, photos: 0);
        SeedRequest(T(31), "Leaking toilet seal", "Water collects around the base of the toilet after flushing.",
            MaintenanceCategory.Plumbing, Priority.Medium, RequestStatus.Approved, hoursAgo: 24 * 110, luis, null, photos: 0);
        SeedRequest(T(32), "Bedroom ceiling light not working", "Ceiling light stopped working; bulb replaced and still nothing.",
            MaintenanceCategory.Electrical, Priority.Low, RequestStatus.Approved, hoursAgo: 24 * 125, aisha, null, photos: 0);
        SeedRequest(T(34), "Carpet stain from leak above", "Brown stain on the hallway carpet after leak from the flat above was fixed.",
            MaintenanceCategory.Cleaning, Priority.Low, RequestStatus.Approved, hoursAgo: 24 * 140, grace, null, photos: 0);
        SeedRequest(T(35), "AC remote control missing", "Lost the AC remote; unit can't be switched on.",
            MaintenanceCategory.AirConditioning, Priority.Low, RequestStatus.Rejected, hoursAgo: 24 * 19, null, null, photos: 0);

        SeedNotices(manager.Id, props);
        SeedDocuments(manager.Id, props, emma);
        SeedNotifications(manager, emma, james);

        InviteCodes["WELCOME24"] = (UserRole.Tenant, Units.First(u => u.Status == UnitStatus.Vacant).Id);
        InviteCodes["CREW2026"] = (UserRole.Worker, null);
        AddShowcaseData();
    }

    /// <summary>
    /// The project owners' accounts plus a wider portfolio. Also runs once on an existing database (SupabaseBootstrapper),
    /// so it only adds what is missing. Accounts added here get <see cref="DemoPassword"/>.
    /// </summary>
    public void AddShowcaseData()
    {
        if (Properties.Any(p => p.Id == IdFor("property:mpl"))) return;
        var rng = new Random(225);
        var before = Users.ToHashSet();

        var ahmed = Users.FirstOrDefault(u => u.Email.Equals(OwnerEmail, StringComparison.OrdinalIgnoreCase))
                    ?? AddUser("ahmed", "Ahmed Raza", OwnerEmail, "+44 161 555 0225", UserRole.Manager, daysAgo: 365);

        var maple = AddProperty("mpl", "Maple House", "MPL", "21 Maple Street", "Liverpool", "L1 5DN", PropertyType.ApartmentBuilding, 2019,
            "Modern city-centre apartments with a roof terrace and secure cycle storage.", floors: 4, perFloor: 4, rng, ahmed.Id);
        var station = AddProperty("stn", "Station Yard", "STN", "8 Station Approach", "York", "YO24 1AB", PropertyType.MixedUse, 1932,
            "Restored railway warehouse with studios upstairs and small shops on the ground floor.", floors: 3, perFloor: 4, rng, ahmed.Id);
        // Homes that people can choose when they sign up
        foreach (var u in maple.Units.Where(u => u.Floor == 4).Concat(station.Units.Where(u => u.Floor == 3))) u.Status = UnitStatus.Vacant;

        (string First, string Last)[] people =
        [
            ("Bilal", "Hussain"), ("Charlotte", "Webb"), ("Hamza", "Malik"), ("Emily", "Foster"), ("Omar", "Farooq"), ("Jessica", "Lane"), ("Zain", "Akhtar"),
            ("Laura", "Pritchard"), ("Hassan", "Raza"), ("Katie", "Osborne"), ("Sana", "Qureshi"), ("Peter", "Lowe"), ("Mariam", "Siddiqui"), ("Connor", "Gray"),
            ("Ayesha", "Tariq"), ("Rebecca", "Stone"), ("Faisal", "Mahmood"), ("Joanna", "Reeves"), ("Imran", "Sheikh"), ("Natalie", "Cross")
        ];
        var usman = Tenants.FirstOrDefault(t => UserById(t.UserId).Email.Equals(OwnerTenantEmail, StringComparison.OrdinalIgnoreCase))
                    ?? AddTenant("usman", "Usman", OwnerTenantEmail, "+44 7700 900225", maple.Units.First(u => u.UnitNumber == "2A"), rng, monthsAgo: 8);
        var added = new List<Tenant>();
        foreach (var unit in maple.Units.Concat(station.Units).Where(u => u.Status == UnitStatus.Occupied && ActiveTenancyForUnit(u.Id) is null).ToList())
        {
            if (added.Count == people.Length) { unit.Status = UnitStatus.Vacant; continue; }
            var (f, l) = people[added.Count];
            added.Add(AddTenant($"x{added.Count}", $"{f} {l}", $"{f}.{l}@example.com".ToLowerInvariant(), $"+44 7700 8{rng.Next(10000, 99999)}", unit, rng, rng.Next(2, 30)));
        }
        Tenant A(int i) => added[i % added.Count];
        Worker W(string key) => Workers.First(w => w.Id == IdFor("worker:" + key));

        var nadia = AddWorker("nadia", "Nadia Karim", "nadia.karim@rentcare.demo", "+44 7700 900809", "Karim Decorating", [MaintenanceCategory.StructuralDamage, MaintenanceCategory.Cleaning], 34, 4.8, WorkerAvailability.Available);
        var owen = AddWorker("owen", "Owen Blake", "owen.blake@rentcare.demo", "+44 7700 900810", "Blake Electrical", [MaintenanceCategory.Electrical, MaintenanceCategory.AirConditioning], 46, 4.7, WorkerAvailability.Available);

        SeedRequest(usman, "Shower water goes cold after a minute", "The shower starts hot and turns cold after about a minute. The kitchen tap stays hot.",
            MaintenanceCategory.Heating, Priority.High, RequestStatus.Submitted, hoursAgo: 3, null, "Someone is home after 4 pm.", photos: 1);
        SeedRequest(usman, "Hallway light switch loose", "The switch plate moves when pressed and sometimes the light does not come on.",
            MaintenanceCategory.Electrical, Priority.Medium, RequestStatus.InProgress, hoursAgo: 29, owen, "Please call before arriving.", photos: 1, scheduleInHours: -1);
        SeedRequest(usman, "Kitchen tap dripping", "Slow drip from the mixer tap, about one drop every second.",
            MaintenanceCategory.Plumbing, Priority.Low, RequestStatus.Completed, hoursAgo: 70, W("james"), null, photos: 1);
        SeedRequest(usman, "Bedroom window handle broken", "The handle came off so the window can no longer be opened.",
            MaintenanceCategory.StructuralDamage, Priority.Medium, RequestStatus.Approved, hoursAgo: 24 * 24, nadia, null, photos: 0);

        SeedRequest(A(0), "Boiler makes a banging noise", "Loud banging for the first ten minutes whenever the heating starts.",
            MaintenanceCategory.Heating, Priority.High, RequestStatus.UnderReview, hoursAgo: 5, null, null, photos: 1);
        SeedRequest(A(1), "Bathroom tiles coming loose", "Three wall tiles next to the bath are loose and one has cracked.",
            MaintenanceCategory.StructuralDamage, Priority.Medium, RequestStatus.Assigned, hoursAgo: 16, nadia, null, photos: 2, scheduleInHours: 24);
        SeedRequest(A(2), "Fridge not cooling", "Food is spoiling. The freezer still works but the fridge stays at room temperature.",
            MaintenanceCategory.Appliances, Priority.High, RequestStatus.Accepted, hoursAgo: 21, W("luis"), null, photos: 1, scheduleInHours: 4);
        SeedRequest(A(4), "Lift stuck on the second floor", "The lift stops between floors and the doors do not open fully.",
            MaintenanceCategory.Other, Priority.Emergency, RequestStatus.Accepted, hoursAgo: 2, W("marek"), null, photos: 0, scheduleInHours: 1);
        SeedRequest(A(5), "Ants in the kitchen", "A line of ants comes in under the back door every evening.",
            MaintenanceCategory.PestControl, Priority.Low, RequestStatus.Assigned, hoursAgo: 33, W("ben"), null, photos: 0, scheduleInHours: 50);
        SeedRequest(A(6), "No power in the living room", "All sockets in the living room stopped working. The breaker trips again when reset.",
            MaintenanceCategory.Electrical, Priority.High, RequestStatus.InProgress, hoursAgo: 14, W("priya"), "Dog in the kitchen.", photos: 1, scheduleInHours: 2);
        SeedRequest(A(7), "Front door lock is stiff", "The key only turns after several attempts.",
            MaintenanceCategory.Other, Priority.Medium, RequestStatus.Completed, hoursAgo: 55, W("marek"), null, photos: 0);
        SeedRequest(A(8), "Gutter overflowing", "Water pours over the gutter above the entrance when it rains.",
            MaintenanceCategory.StructuralDamage, Priority.Medium, RequestStatus.Submitted, hoursAgo: 8, null, null, photos: 1);
        SeedRequest(A(9), "Air vent rattling", "The ceiling vent in the hallway rattles all night.",
            MaintenanceCategory.AirConditioning, Priority.Low, RequestStatus.Approved, hoursAgo: 24 * 7, owen, null, photos: 0);
        SeedRequest(A(10), "Blocked kitchen sink", "The sink drains very slowly and smells.",
            MaintenanceCategory.Plumbing, Priority.Medium, RequestStatus.Approved, hoursAgo: 24 * 11, W("luis"), null, photos: 1);
        SeedRequest(A(11), "Paint peeling in the bathroom", "Paint is flaking off the ceiling above the shower.",
            MaintenanceCategory.StructuralDamage, Priority.Low, RequestStatus.Approved, hoursAgo: 24 * 29, nadia, null, photos: 0);
        SeedRequest(A(3), "Storage heater not charging", "The heater in the bedroom is cold every morning.",
            MaintenanceCategory.Heating, Priority.High, RequestStatus.Approved, hoursAgo: 24 * 47, W("tom"), null, photos: 0);

        Notices.Add(new PropertyNotice { PropertyId = maple.Id, Title = "Roof terrace reopens on Saturday", Body = "The new decking is finished. The terrace is open again from 8:00 to 22:00 every day.", Category = NoticeCategory.Event, PublishedAt = _now.AddHours(-9), AuthorUserId = ahmed.Id });
        Notices.Add(new PropertyNotice { PropertyId = maple.Id, Title = "Lift engineer on site today", Body = "An engineer is repairing the lift. Please use the stairs and contact us if you need help getting to your floor.", Category = NoticeCategory.Maintenance, IsPinned = true, PublishedAt = _now.AddHours(-2), AuthorUserId = ahmed.Id });
        Notices.Add(new PropertyNotice { PropertyId = station.Id, Title = "New parcel lockers", Body = "Parcel lockers are now next to the main entrance. Couriers send the code to your phone.", Category = NoticeCategory.General, PublishedAt = _now.AddDays(-2), AuthorUserId = ahmed.Id });

        foreach (var r in Requests.Where(r => r.TenantId == usman.Id).ToList())
            Notify(usman.UserId, r.Status == RequestStatus.Approved ? NotificationType.RequestApproved : NotificationType.StatusChanged, r.Status == RequestStatus.Approved ? "Repair completed" : "Request updated",
                $"{r.ReferenceNumber} · {r.Title} is now {Application.Common.Display.Label(r.Status).ToLowerInvariant()}.", r.Id, r.UpdatedAt, read: r.Status == RequestStatus.Approved);
        foreach (var r in Requests.Where(r => r.Status is RequestStatus.Submitted or RequestStatus.Completed).OrderByDescending(r => r.UpdatedAt).Take(6).ToList())
            Notify(ahmed.Id, r.Status == RequestStatus.Completed ? NotificationType.RepairCompleted : NotificationType.RequestSubmitted,
                r.Status == RequestStatus.Completed ? "Repair awaiting approval" : "New request", $"{r.ReferenceNumber} · {r.Title}", r.Id, r.UpdatedAt);

        foreach (var u in Users.Where(u => !before.Contains(u))) RegisteredPasswords[u.Email] = DemoPassword;
    }

    private User AddUser(string key, string name, string email, string phone, UserRole role, int daysAgo)
    {
        var u = new User
        {
            Id = IdFor("user:" + key), FullName = name, Email = email, Phone = phone, Role = role,
            CreatedAt = _now.AddDays(-daysAgo), LastLoginAt = _now.AddHours(-daysAgo % 48)
        };
        Users.Add(u);
        return u;
    }

    private Property AddProperty(string key, string name, string code, string address, string city, string postcode, PropertyType type, int year,
        string description, int floors, int perFloor, Random rng, Guid managerId)
    {
        var p = new Property
        {
            Id = IdFor("property:" + key), Name = name, Code = code, AddressLine = address, City = city, PostalCode = postcode,
            Type = type, YearBuilt = year, Description = description, ManagerUserId = managerId, CreatedAt = _now.AddDays(-800)
        };
        Properties.Add(p);
        for (var f = 1; f <= floors; f++)
        for (var n = 0; n < perFloor; n++)
        {
            var bedrooms = type == PropertyType.StudentHousing ? 1 : rng.Next(1, 4);
            var unit = new Unit
            {
                Id = IdFor($"unit:{key}:{f}{n}"), PropertyId = p.Id, Property = p,
                UnitNumber = type == PropertyType.Townhouse ? $"{(f - 1) * perFloor + n + 1}" : $"{f}{(char)('A' + n)}",
                Floor = type == PropertyType.Townhouse ? 0 : f, Bedrooms = bedrooms, Bathrooms = bedrooms >= 3 ? 2 : 1,
                AreaSqm = 28 + bedrooms * 22 + rng.Next(0, 15),
                MonthlyRent = type switch
                {
                    PropertyType.StudentHousing => 640 + rng.Next(0, 6) * 20,
                    PropertyType.Townhouse => 1150 + bedrooms * 180 + rng.Next(0, 5) * 25,
                    _ => 850 + bedrooms * 210 + rng.Next(0, 6) * 25
                },
                Status = rng.NextDouble() < 0.86 ? UnitStatus.Occupied : UnitStatus.Vacant,
                CreatedAt = p.CreatedAt
            };
            p.Units.Add(unit);
            Units.Add(unit);
        }
        // Guarantee the main demo unit is occupied and one unit is under maintenance.
        if (key == "hbr") p.Units.First(u => u.UnitNumber == "4B").Status = UnitStatus.Occupied;
        if (key == "fdy") p.Units.First(u => u.Status == UnitStatus.Vacant).Status = UnitStatus.UnderMaintenance;
        return p;
    }

    private Tenant AddTenant(string key, string name, string email, string phone, Unit unit, Random rng, int monthsAgo)
    {
        var user = AddUser("tenant-user:" + key, name, email, phone, UserRole.Tenant, daysAgo: monthsAgo * 30 + 5);
        var tenant = new Tenant
        {
            Id = IdFor("tenant:" + key), UserId = user.Id, User = user, CreatedAt = user.CreatedAt,
            EmergencyContactName = key == "emma" ? "Robert Clarke" : null,
            EmergencyContactPhone = key == "emma" ? "+44 7700 900413" : null
        };
        var start = DateOnly.FromDateTime(_now.AddMonths(-monthsAgo).Date);
        var tenancy = new Tenancy
        {
            Id = IdFor("tenancy:" + key), TenantId = tenant.Id, Tenant = tenant, UnitId = unit.Id, Unit = unit,
            StartDate = start, EndDate = start.AddMonths((monthsAgo / 12 + 1) * 12).AddDays(-1),
            MonthlyRent = unit.MonthlyRent, Deposit = Math.Round(unit.MonthlyRent * 1.15m), CreatedAt = user.CreatedAt
        };
        unit.Status = UnitStatus.Occupied;
        tenant.Tenancies.Add(tenancy);
        Tenants.Add(tenant);
        Tenancies.Add(tenancy);
        return tenant;
    }

    private Worker AddWorker(string key, string name, string email, string phone, string? company, List<MaintenanceCategory> specs, decimal rate, double rating, WorkerAvailability availability)
    {
        var user = AddUser("worker-user:" + key, name, email, phone, UserRole.Worker, daysAgo: 400);
        var w = new Worker
        {
            Id = IdFor("worker:" + key), UserId = user.Id, User = user, CompanyName = company, Specialisations = specs,
            HourlyRate = rate, Rating = rating, Availability = availability, MaxConcurrentJobs = 5, CreatedAt = user.CreatedAt
        };
        Workers.Add(w);
        return w;
    }

    /// <summary>Only emergencies are visited outside the working day.</summary>
    private static DateTimeOffset VisitTime(DateTimeOffset t, Priority priority) =>
        RoundToHalfHour(priority == Priority.Emergency || t.Hour is >= 7 and < 14 ? t : t.AddHours(7 + t.Hour % 7 - t.Hour));

    private void SeedRequest(Tenant tenant, string title, string description, MaintenanceCategory category, Priority priority,
        RequestStatus target, int hoursAgo, Worker? worker, string? access, int photos, int? scheduleInHours = null)
    {
        var tenancy = ActiveTenancy(tenant.Id)!;
        var unit = Units.First(u => u.Id == tenancy.UnitId);
        var created = _now.AddHours(-hoursAgo);
        var managerId = Users.First(u => u.Role == UserRole.Manager).Id;
        var tenantUserId = tenant.UserId;

        var req = new MaintenanceRequest
        {
            ReferenceNumber = NextReference(), Title = title, Description = description, Category = category, Priority = priority,
            PropertyId = unit.PropertyId, UnitId = unit.Id, TenantId = tenant.Id, CreatedAt = created, UpdatedAt = created,
            AccessInstructions = access, PermissionToEnter = access is not null,
            PreferredVisitDate = DateOnly.FromDateTime(created.AddDays(1).Date), PreferredTimeWindow = "Morning (8:00–12:00)"
        };
        req.StatusHistory.Add(new RequestStatusHistory
        {
            MaintenanceRequestId = req.Id, FromStatus = null, ToStatus = RequestStatus.Submitted, ChangedByUserId = tenantUserId,
            CreatedAt = created, Note = "Request submitted from the RentCare mobile app."
        });
        Requests.Add(req);

        for (var i = 0; i < photos; i++)
        {
            Attachments.Add(new RequestAttachment
            {
                MaintenanceRequestId = req.Id, Kind = AttachmentKind.IssuePhoto, FileName = $"issue-{i + 1}.jpg", ContentType = "image/svg+xml",
                SizeBytes = 180_000 + i * 42_000, StoragePath = $"requests/{req.Id}/issue-{i + 1}.jpg",
                Url = DemoImages.Photo(category, $"{Shorten(title)} · photo {i + 1}", i), UploadedByUserId = tenantUserId, CreatedAt = created
            });
        }

        // Build the path from Submitted to the target status
        RequestStatus[] path = target switch
        {
            RequestStatus.Rejected => [RequestStatus.UnderReview, RequestStatus.Rejected],
            RequestStatus.Reopened => [RequestStatus.UnderReview, RequestStatus.Assigned, RequestStatus.Accepted, RequestStatus.InProgress, RequestStatus.Completed, RequestStatus.Reopened],
            _ => Domain.Workflow.MaintenanceWorkflow.HappyPath.Skip(1).TakeWhile(s => s <= target).ToArray()
        };
        if (target == RequestStatus.Submitted) path = [];

        var span = target is RequestStatus.Approved or RequestStatus.Rejected
            ? Math.Min(Math.Max(1, hoursAgo - 1), priority switch { Priority.Emergency => 7, Priority.High => 30, Priority.Medium => 64, _ => 110 })
            : Math.Max(1, hoursAgo - 1);
        WorkOrder? wo = null;
        for (var i = 0; i < path.Length; i++)
        {
            var status = path[i];
            var at = created.AddHours(span * (i + 1) / (double)(path.Length + 1));
            Guid actor = status is RequestStatus.Accepted or RequestStatus.InProgress or RequestStatus.Completed ? worker!.UserId : managerId;
            string? note = status switch
            {
                RequestStatus.UnderReview => "Reviewing details and photos.",
                RequestStatus.Assigned => $"Assigned to {worker!.User!.FullName}.",
                RequestStatus.Accepted => "Job accepted.",
                RequestStatus.InProgress => "On site, work started.",
                RequestStatus.Completed => "Repair completed and tested.",
                RequestStatus.Approved => "Work inspected and approved.",
                RequestStatus.Rejected => category == MaintenanceCategory.AirConditioning
                    ? "Replacement remotes are a tenant responsibility (see Tenant Maintenance Handbook §4)."
                    : "This can be fixed using the thermostat guide in Documents. No visit required.",
                RequestStatus.Reopened => "Leak has returned under the sink. Tenant reported water again after two days.",
                _ => null
            };
            var entry = req.ChangeStatus(status, actor, note);
            entry.CreatedAt = at;
            req.UpdatedAt = at;
            if (status == RequestStatus.Approved) req.ResolvedAt = at;

            if (status == RequestStatus.Assigned && worker is not null)
            {
                wo = new WorkOrder
                {
                    MaintenanceRequestId = req.Id, MaintenanceRequest = req, WorkerId = worker.Id, Worker = worker,
                    Status = WorkOrderStatus.Pending, CreatedAt = at, EstimatedHours = priority >= Priority.High ? 2 : 1.5m,
                    ScheduledFor = VisitTime(scheduleInHours is { } sh ? _now.AddHours(sh) : at.AddHours(20), priority),
                    ManagerInstructions = priority == Priority.Emergency ? "Emergency — attend as soon as possible and update the tenant." : "Please confirm the visit time with the tenant."
                };
                WorkOrders.Add(wo);
                req.WorkOrder = wo;
                wo.Updates.Add(new WorkUpdate { WorkOrderId = wo.Id, AuthorUserId = managerId, Type = WorkUpdateType.StatusChange, Message = "Work order created and assigned.", NewStatus = WorkOrderStatus.Pending, CreatedAt = at });
            }
            if (wo is null) continue;
            switch (status)
            {
                case RequestStatus.Accepted:
                    wo.Status = WorkOrderStatus.Accepted; wo.AcceptedAt = at;
                    wo.Updates.Add(new WorkUpdate { WorkOrderId = wo.Id, AuthorUserId = worker!.UserId, Type = WorkUpdateType.StatusChange, Message = "Accepted the job.", NewStatus = WorkOrderStatus.Accepted, CreatedAt = at });
                    break;
                case RequestStatus.InProgress:
                    wo.Status = WorkOrderStatus.InProgress; wo.StartedAt = at;
                    wo.Updates.Add(new WorkUpdate { WorkOrderId = wo.Id, AuthorUserId = worker!.UserId, Type = WorkUpdateType.StatusChange, Message = "Arrived on site and started work.", NewStatus = WorkOrderStatus.InProgress, CreatedAt = at });
                    Attachments.Add(new RequestAttachment { MaintenanceRequestId = req.Id, WorkOrderId = wo.Id, Kind = AttachmentKind.BeforePhoto, FileName = "before-1.jpg", ContentType = "image/svg+xml", SizeBytes = 210_000, StoragePath = $"workorders/{wo.Id}/before-1.jpg", Url = DemoImages.Photo(category, "Before repair", 3), UploadedByUserId = worker.UserId, CreatedAt = at });
                    wo.Updates.Add(new WorkUpdate { WorkOrderId = wo.Id, AuthorUserId = worker.UserId, Type = WorkUpdateType.Note, Message = DiagnosisNote(category), CreatedAt = at.AddMinutes(25) });
                    break;
                case RequestStatus.Completed:
                    wo.Status = WorkOrderStatus.Completed; wo.CompletedAt = at; wo.ActualHours = wo.EstimatedHours + 0.5m;
                    wo.CompletionSummary = CompletionNote(category);
                    wo.Updates.Add(new WorkUpdate { WorkOrderId = wo.Id, AuthorUserId = worker!.UserId, Type = WorkUpdateType.StatusChange, Message = "Marked the job as completed.", NewStatus = WorkOrderStatus.Completed, CreatedAt = at });
                    Attachments.Add(new RequestAttachment { MaintenanceRequestId = req.Id, WorkOrderId = wo.Id, Kind = AttachmentKind.AfterPhoto, FileName = "after-1.jpg", ContentType = "image/svg+xml", SizeBytes = 198_000, StoragePath = $"workorders/{wo.Id}/after-1.jpg", Url = DemoImages.Photo(category, "After repair", 4), UploadedByUserId = worker.UserId, CreatedAt = at });
                    break;
                case RequestStatus.Approved:
                    wo.Status = WorkOrderStatus.Closed;
                    break;
                case RequestStatus.Reopened:
                    wo.Status = WorkOrderStatus.Closed;
                    req.Notes.Add(new RequestNote { MaintenanceRequestId = req.Id, AuthorUserId = managerId, Body = "Asked James to re-attend; check the trap seal and the wall outlet.", IsInternal = true, CreatedAt = at.AddMinutes(10) });
                    break;
            }
        }

        if (target is RequestStatus.UnderReview or RequestStatus.Submitted && priority >= Priority.High)
            req.Notes.Add(new RequestNote { MaintenanceRequestId = req.Id, AuthorUserId = managerId, Body = "Flagged for same-day triage.", IsInternal = true, CreatedAt = created.AddMinutes(40) });
        if (target == RequestStatus.Approved && hoursAgo > 24 * 30)
            req.Notes.Add(new RequestNote { MaintenanceRequestId = req.Id, AuthorUserId = managerId, Body = "Invoice received and matched to work order.", IsInternal = true, CreatedAt = req.UpdatedAt ?? created });
    }

    private static string Shorten(string s) => s.Length <= 28 ? s : s[..26] + "…";

    private static DateTimeOffset RoundToHalfHour(DateTimeOffset t)
    {
        var local = t.ToLocalTime();
        var minutes = local.Minute < 30 ? 0 : 30;
        return new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, minutes, 0, local.Offset);
    }

    private static string DiagnosisNote(MaintenanceCategory c) => c switch
    {
        MaintenanceCategory.Plumbing => "Found worn compression fitting and perished washer. Replacing both.",
        MaintenanceCategory.Heating => "Air lock and sticking valve pin identified. Bleeding system and freeing the valve.",
        MaintenanceCategory.Electrical => "Isolated the circuit. Faulty fitting identified, replacing with new unit.",
        MaintenanceCategory.Appliances => "Control board relay failed. Fitting a replacement part from van stock.",
        MaintenanceCategory.PestControl => "Entry points found behind kitchen units. Sealing and placing bait stations.",
        MaintenanceCategory.StructuralDamage => "Assessed damage; surface issue only. Repairing and making good.",
        MaintenanceCategory.AirConditioning => "Condensate line blocked. Flushing and re-fixing the drain pipe.",
        _ => "Assessed the issue and started the repair."
    };

    private static string CompletionNote(MaintenanceCategory c) => c switch
    {
        MaintenanceCategory.Plumbing => "Replaced fitting and washer, tested under pressure for 15 minutes. No leaks.",
        MaintenanceCategory.Heating => "System bled, valve freed and re-balanced. All radiators heating evenly.",
        MaintenanceCategory.Electrical => "Replaced faulty fitting, tested circuit (RCD and insulation). Safe to use.",
        MaintenanceCategory.Appliances => "Replaced relay, ran a full test cycle successfully.",
        MaintenanceCategory.PestControl => "Treatment completed, entry points sealed. Follow-up visit booked in 14 days.",
        _ => "Repair completed and area left clean."
    };

    private void SeedNotices(Guid authorId, Property[] props)
    {
        Notices.Add(new PropertyNotice { PropertyId = props[0].Id, Title = "Water shut-off: Thursday 9:00–11:00", Body = "Contractors will replace the main stopcock on the ground floor. Water will be off to all apartments between 9:00 and 11:00. Please store some water in advance.", Category = NoticeCategory.Maintenance, IsPinned = true, PublishedAt = _now.AddHours(-20), ExpiresAt = _now.AddDays(4), AuthorUserId = authorId });
        Notices.Add(new PropertyNotice { PropertyId = null, Title = "Winter heating tips", Body = "Keep the heating on low when you are away to prevent frozen pipes, bleed radiators if they are cold at the top, and report boiler fault codes through the app straight away.", Category = NoticeCategory.General, PublishedAt = _now.AddDays(-3), AuthorUserId = authorId });
        Notices.Add(new PropertyNotice { PropertyId = props[0].Id, Title = "Fire alarm test every Monday at 10:00", Body = "The weekly fire alarm test takes place every Monday at 10:00 and lasts under a minute. If the alarm sounds at any other time, evacuate immediately.", Category = NoticeCategory.Safety, PublishedAt = _now.AddDays(-9), AuthorUserId = authorId });
        Notices.Add(new PropertyNotice { PropertyId = props[1].Id, Title = "Courtyard garden refresh", Body = "Gardeners will replant the courtyard beds next week. Please keep bikes clear of the planting area.", Category = NoticeCategory.Event, PublishedAt = _now.AddDays(-5), AuthorUserId = authorId });
        Notices.Add(new PropertyNotice { PropertyId = props[2].Id, Title = "Lift maintenance on 2 January", Body = "The passenger lift will be out of service from 8:00 to 16:00 for its annual inspection.", Category = NoticeCategory.Maintenance, PublishedAt = _now.AddDays(-1), AuthorUserId = authorId });
        Notices.Add(new PropertyNotice { PropertyId = null, Title = "Holiday office hours", Body = "The management office closes 24–26 December and 1 January. Emergency repairs can still be reported through the app 24/7.", Category = NoticeCategory.General, IsPinned = true, PublishedAt = _now.AddDays(-2), AuthorUserId = authorId });
    }

    private void SeedDocuments(Guid uploaderId, Property[] props, Tenant emma)
    {
        void Add(string title, DocumentCategory cat, DocumentVisibility vis, Guid? propertyId, bool knowledge, int daysAgo, long size, string? text = null, Guid? tenantId = null) =>
            Documents.Add(new Document
            {
                Title = title, Category = cat, Visibility = vis, PropertyId = propertyId, TenantId = tenantId, IsKnowledgeSource = knowledge,
                FileName = title.ToLowerInvariant().Replace(" ", "-").Replace("&", "and").Replace("–", "-") + ".pdf",
                SizeBytes = size, StoragePath = $"documents/{Guid.NewGuid()}.pdf", ExtractedText = text, UploadedByUserId = uploaderId,
                CreatedAt = _now.AddDays(-daysAgo)
            });

        Add("Tenant Maintenance Handbook", DocumentCategory.Manual, DocumentVisibility.Everyone, null, true, 120, 1_840_000, DemoKnowledge.Handbook);
        Add("Emergency Repairs Policy", DocumentCategory.Policy, DocumentVisibility.Everyone, null, true, 200, 412_000, DemoKnowledge.Emergency);
        Add("Heating and Hot Water Guide", DocumentCategory.Manual, DocumentVisibility.Everyone, null, true, 60, 655_000, DemoKnowledge.Heating);
        Add("Pest Control Procedure", DocumentCategory.Policy, DocumentVisibility.Everyone, null, true, 90, 298_000, DemoKnowledge.Pests);
        Add("Damp and Mould Guidance", DocumentCategory.Manual, DocumentVisibility.Everyone, null, true, 45, 520_000, DemoKnowledge.Damp);
        Add("Contractor Site Safety Standards", DocumentCategory.Policy, DocumentVisibility.Workers, null, true, 150, 730_000, DemoKnowledge.Contractor);
        Add("Fire Safety and Evacuation Plan – Harbour View", DocumentCategory.Inspection, DocumentVisibility.Tenants, props[0].Id, false, 210, 1_120_000);
        Add("Gas Safety Certificate 2026 – Harbour View", DocumentCategory.Inspection, DocumentVisibility.Tenants, props[0].Id, false, 75, 240_000);
        Add("Tenancy Agreement – Emma Clarke – 4B", DocumentCategory.Lease, DocumentVisibility.Tenants, props[0].Id, false, 420, 880_000, null, emma.Id);
        Add("Q3 Maintenance Invoices – Foundry Lofts", DocumentCategory.Invoice, DocumentVisibility.ManagersOnly, props[2].Id, false, 80, 2_310_000);
        Add("Building Insurance Schedule 2026", DocumentCategory.Other, DocumentVisibility.ManagersOnly, null, false, 300, 960_000);
    }

    private void SeedNotifications(User manager, Tenant emma, Worker james)
    {
        var emmaLeak = Requests.First(r => r.TenantId == emma.Id && r.Status == RequestStatus.Submitted);
        Notify(manager.Id, NotificationType.RequestSubmitted, "New high priority request", $"{emmaLeak.ReferenceNumber} · {emmaLeak.Title} — Harbour View 4B", emmaLeak.Id, emmaLeak.CreatedAt);
        foreach (var r in Requests.Where(r => r.Status == RequestStatus.Completed))
            Notify(manager.Id, NotificationType.RepairCompleted, "Repair awaiting approval", $"{r.ReferenceNumber} · {r.Title} was marked complete.", r.Id, r.UpdatedAt);
        var emergency = Requests.First(r => r.Priority == Priority.Emergency && r.Status == RequestStatus.Assigned);
        Notify(manager.Id, NotificationType.RequestSubmitted, "Emergency request", $"{emergency.ReferenceNumber} · {emergency.Title}", emergency.Id, emergency.CreatedAt, read: true);

        foreach (var r in Requests.Where(r => r.TenantId == emma.Id))
        {
            var last = r.StatusHistory.OrderByDescending(h => h.CreatedAt).First();
            Notify(emma.UserId, r.Status == RequestStatus.Approved ? NotificationType.RequestApproved : NotificationType.StatusChanged,
                r.Status == RequestStatus.Approved ? "Repair completed" : $"Request {(r.Status == RequestStatus.Submitted ? "received" : "updated")}",
                $"{r.ReferenceNumber} · {r.Title} is now {Application.Common.Display.Label(r.Status).ToLowerInvariant()}.", r.Id, last.CreatedAt, read: r.Status == RequestStatus.Approved);
        }
        Notify(emma.UserId, NotificationType.Announcement, "New announcement", "Water shut-off: Thursday 9:00–11:00", null, _now.AddHours(-20));

        foreach (var wo in WorkOrders.Where(w => w.WorkerId == james.Id && w.Status == WorkOrderStatus.Pending))
        {
            var r = wo.MaintenanceRequest!;
            Notify(james.UserId, NotificationType.WorkerAssigned, r.Priority == Priority.Emergency ? "Emergency job assigned" : "New job assigned",
                $"{r.ReferenceNumber} · {r.Title}", r.Id, wo.CreatedAt);
        }
        var reopened = Requests.FirstOrDefault(r => r.Status == RequestStatus.Reopened);
        if (reopened is not null)
            Notify(james.UserId, NotificationType.RequestReopened, "Job reopened", $"{reopened.ReferenceNumber} · {reopened.Title} needs another visit.", reopened.Id, reopened.UpdatedAt, read: true);
    }
}
