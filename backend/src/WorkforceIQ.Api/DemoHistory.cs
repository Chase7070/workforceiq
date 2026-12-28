using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

/// <summary>
/// Two years of an invented company, ending yesterday. It does not write finished records: it signs in as each person on each day and does their work
/// through the same actions the pages use, so tasks, authority, payments, history and reports agree with each other. The same random seed is used every time.
/// </summary>
public class DemoHistory(string connection, UserManager<Account> users, string password, ILogger log)
{
    sealed class Clock : TimeProvider { public DateTimeOffset Now; public override DateTimeOffset GetUtcNow() => Now; }

    const string Started = "Demo history started", Finished = "Demo history finished";
    readonly DbContextOptions<Db> options = new DbContextOptionsBuilder<Db>().UseNpgsql(connection).Options;
    readonly Random random = new(20261228);
    readonly Clock clock = new();
    readonly Dictionary<DateOnly, List<Func<DateOnly, Task>>> later = [];
    readonly Dictionary<int, DateOnly> ready = [];
    readonly Dictionary<int, decimal> amounts = [];
    readonly List<(int Employee, DateOnly Day, int Claim, int Minutes, string Note)> worked = [];
    readonly HashSet<string> addresses = [];
    readonly HashSet<string> names = [];
    List<Employee> staff = [];
    int refused;
    DateOnly closing;

    /// <summary>Only an empty database is filled. One that already holds quotes or claims is never touched.</summary>
    public static async Task Run(string connection, UserManager<Account> users, string password, ILogger log)
    {
        await using var db = new Db(new DbContextOptionsBuilder<Db>().UseNpgsql(connection).Options);
        if (await db.Audit.AnyAsync(a => a.Action == Started) && !await db.Audit.AnyAsync(a => a.Action == Finished))
            throw new InvalidOperationException("Loading the demo data was interrupted, so this database is only half filled. Drop it, create it again and start once more.");
        if (await db.Claims.AnyAsync() || await db.Quotes.AnyAsync()) return;
        await new DemoHistory(connection, users, password, log).Fill();
    }

    async Task Fill()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        log.LogInformation("Creating the demo data. This happens once and takes a minute or two.");
        var today = new Desk(null!, TimeProvider.System, new()).Today;
        var (first, claimsFrom) = (today.AddDays(-730), today.AddDays(-365));
        await Prepare(first);
        for (var day = first; day < today; day = day.AddDays(1))
        {
            if (day == claimsFrom) await Budgets(day);
            if (!CostRules.IsWorkday(day)) continue;
            foreach (var due in later.Keys.Where(d => d <= day).Order().ToList())
            {
                foreach (var action in later[due].ToList()) await Try(() => action(day));
                later.Remove(due);
            }
            for (var n = random.Next(1, 5); n > 0; n--) await Try(() => Sell(day));
            await Renewals(day);
            if (day.Day <= 7 && later.Count > 0 && closing != CostRules.MonthOf(day)) { closing = CostRules.MonthOf(day); await MonthEnd(day); }
            if (day < claimsFrom) continue;
            // One wet week brings far more claims, so the monthly charts have something to explain. The last days are busy too, so there is open work at every step.
            var storm = day.DayNumber - claimsFrom.DayNumber is >= 200 and < 210;
            var busy = day >= today.AddDays(-13);
            for (var n = storm ? random.Next(3, 7) : busy ? random.Next(2, 5) : random.NextDouble() < .78 ? 1 : 0; n > 0; n--) await Try(() => Report(day));
            await Leave(day, today);
            await WorkThroughTasks(day, 10);
            await WorkThroughTasks(day, 14);
            if (day.Day == 1) log.LogInformation("Demo data up to {Day}", day);
        }
        await Hours(claimsFrom, today);
        await NextDays(today);
        await Note(Finished, DateTimeOffset.UtcNow);
        log.LogInformation("Demo data ready after {Seconds} seconds. {Refused} actions were refused by the business rules and skipped.", (int)watch.Elapsed.TotalSeconds, refused);
    }

    // ---------- helpers ----------

    async Task As(Employee who, DateTimeOffset at, Func<Desk, Task> act)
    {
        clock.Now = at;
        await using var db = new Db(options);
        var me = await db.Employees.Include(e => e.Department).Include(e => e.Delegations).FirstAsync(e => e.Id == who.Id);
        await act(new Desk(db, clock, new CurrentUser { Employee = me }));
    }

    async Task Try(Func<Task> action)
    {
        try { await action(); }
        catch (RuleException e) { refused++; log.LogDebug("Demo action refused: {Why}", e.Message); }
    }

    async Task Note(string action, DateTimeOffset at)
    {
        await using var db = new Db(options);
        db.Audit.Add(new AuditEvent { At = at, Action = action, Scope = AuditScope.System });
        await db.SaveChangesAsync();
    }

    void Later(DateOnly day, int from, int to, Func<DateOnly, Task> action)
    {
        var on = day.AddDays(random.Next(from, to + 1));
        if (!later.TryGetValue(on, out var list)) later[on] = list = [];
        list.Add(action);
    }

    T Pick<T>(IReadOnlyList<T> from) => from[random.Next(from.Count)];
    Employee Any(params Position[] positions) => Pick(staff.Where(e => positions.Contains(e.Position)).ToList());
    static DateTimeOffset At(DateOnly day, double hour) => Desk.EndOf(day).AddHours(hour - 17);
    DateTimeOffset Around(DateOnly day, int hour) => At(day, hour + random.NextDouble() * 2);

    // ---------- people ----------

    async Task Prepare(DateOnly first)
    {
        await using (var db = new Db(options))
        {
            await db.Delegations.ExecuteUpdateAsync(s => s.SetProperty(d => d.ValidFrom, first));
            var all = await db.Employees.Include(e => e.Department).ToListAsync();
            Employee Named(string name) => all.First(e => e.Name == name);
            var number = all.Count;
            var added = new List<Employee>();
            void Add(string name, Position position, string manager, DelegationKind? kind = null, decimal? limit = null)
            {
                number++;
                var boss = all.Concat(added).First(e => e.Name == manager);
                var e = new Employee { Number = $"E{number:000}", Name = name, Email = name.ToLowerInvariant().Replace(' ', '.') + "@workforceiq.example", Position = position, Department = position == Position.CustomerServiceOfficer ? Named("Mia Carter").Department : boss.Department, Manager = boss };
                if (kind is { } k) e.Delegations.Add(new() { Kind = k, Limit = limit, ValidFrom = first, Reference = $"{(k == DelegationKind.ClaimsDecision ? "DC" : k == DelegationKind.PaymentRelease ? "DF" : "DU")}-{number:000}" });
                added.Add(e);
            }
            Add("Isla Thompson", Position.ClaimsManager, "Helen Moore", DelegationKind.ClaimsDecision, 25_000m);
            Add("Jack Murray", Position.ClaimsOfficer, "Grace Wilson", DelegationKind.ClaimsDecision, 5_000m);
            Add("Sophie Tan", Position.ClaimsOfficer, "Tom Fraser", DelegationKind.ClaimsDecision, 5_000m);
            Add("Manaia Parata", Position.ClaimsOfficer, "Tom Fraser", DelegationKind.ClaimsDecision, 5_000m);
            Add("Ethan Brooks", Position.ClaimsOfficer, "Isla Thompson", DelegationKind.ClaimsDecision, 5_000m);
            Add("Zara Khan", Position.ClaimsOfficer, "Isla Thompson", DelegationKind.ClaimsDecision, 3_000m);
            Add("Leo Hughes", Position.CustomerServiceOfficer, "David Clark");
            Add("Aroha Ngata", Position.CustomerServiceOfficer, "David Clark");
            Add("Finn Gallagher", Position.CustomerServiceOfficer, "David Clark");
            Add("Hana Sato", Position.Underwriter, "Kate Morgan", DelegationKind.Underwriting, 1_500_000m);
            Add("Marcus Bell", Position.Underwriter, "Kate Morgan", DelegationKind.Underwriting, 1_000_000m);
            Add("Ella Fonoti", Position.FinanceOfficer, "Ruby Evans");
            Add("Ravi Patel", Position.FinanceOfficer, "Owen Scott");
            db.Employees.AddRange(added);
            await db.SaveChangesAsync();
            // Most officers handle houses, a few handle cars, and only one handles contents, so the team page has something to warn about.
            Dictionary<string, Product[]> handles = new()
            {
                ["Liam Walker"] = [Product.House], ["Ana Reid"] = [Product.House], ["Jack Murray"] = [Product.House, Product.Car], ["Sophie Tan"] = [Product.House, Product.Contents],
                ["Manaia Parata"] = [Product.Car], ["Ethan Brooks"] = [Product.House], ["Zara Khan"] = [Product.Car],
            };
            await db.Skills.ExecuteDeleteAsync();
            foreach (var e in await db.Employees.Where(e => e.Position == Position.ClaimsOfficer || e.Position == Position.ClaimsManager).ToListAsync())
                db.Skills.AddRange(handles.GetValueOrDefault(e.Name, Enum.GetValues<Product>()).Select(p => new Skill { EmployeeId = e.Id, Product = p }));
            await db.SaveChangesAsync();
            staff = await db.Employees.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
            addresses.UnionWith(await db.Policies.Select(p => p.InsuredItem).ToListAsync());
            names.UnionWith(await db.Customers.Select(c => c.Name).ToListAsync());
        }
        foreach (var e in staff.Where(e => !users.Users.Any(a => a.EmployeeId == e.Id)).ToList())
        {
            var made = await users.CreateAsync(new Account { UserName = e.Email, Email = e.Email, EmployeeId = e.Id, LockoutEnabled = true }, password);
            if (!made.Succeeded) throw new InvalidOperationException(string.Join(" ", made.Errors.Select(x => x.Description)));
        }
        await Note(Started, At(first, 8));
    }

    // ---------- quotes and policies ----------

    static readonly string[] First = ["Amelia", "Noah", "Charlotte", "Oliver", "Isla", "Lucas", "Mila", "George", "Ruby", "Arthur", "Tane", "Kiri", "Wiremu", "Moana", "Priyanka", "Arjun", "Mei", "Wei", "Sina", "Tavita", "Grace", "Henry", "Poppy", "Theo", "Anika", "Rohan", "Yuki", "Min-jun", "Elena", "Mateo", "Freya", "Hugo", "Nina", "Oscar", "Talia", "Ada", "Ben", "Caleb", "Daisy", "Eli", "Faith", "Gabriel", "Harper", "Ivy", "Jonah", "Kahu", "Lena", "Marama", "Nikau", "Olive", "Pania", "Reuben", "Stella", "Tui", "Violet"];
    static readonly string[] Last = ["Anderson", "Baker", "Chen", "Davies", "Edwards", "Faleolo", "Graham", "Henare", "Ioane", "Jensen", "Kapoor", "Li", "Mackenzie", "Ngata", "O'Brien", "Parker", "Quinn", "Rangi", "Singh", "Taylor", "Ueno", "Vaughan", "Wang", "Young", "Zhang", "Campbell", "Morris", "Patel", "Stewart", "Tuala", "Abbott", "Burns", "Cooper", "Dalton", "Ellis", "Fraser", "Gordon", "Hughes", "Irwin", "Johnston", "Kelly", "Lawson", "Marsh", "Nguyen", "Osborne", "Pearson", "Reddy", "Simpson", "Tamihere", "Walsh"];
    static readonly string[] Streets = ["Rata", "Kauri", "Pohutukawa", "Hillcrest", "Seaview", "Ferndale", "Orchard", "Station", "Church", "Matai", "Totara", "Beach", "Ridge", "Valley", "Harbour", "Garden", "Rimu", "Victoria", "Glen", "Manuka"];
    static readonly string[] Kinds = ["Street", "Road", "Avenue", "Place", "Terrace", "Crescent", "Lane"];
    static readonly string[] Suburbs = ["Mount Eden", "Devonport", "Titirangi", "Henderson", "Orewa", "Remuera", "Papakura", "Howick", "Glenfield", "Onehunga", "Takapuna", "Avondale", "Epsom", "Mangere Bridge", "Browns Bay", "Pukekohe", "Point Chevalier", "Te Atatu"];

    static readonly string[] Cars = ["Toyota Corolla", "Toyota Aqua", "Toyota RAV4", "Mazda Demio", "Mazda CX-5", "Suzuki Swift", "Nissan Leaf", "Nissan X-Trail", "Honda Jazz", "Ford Ranger", "Mitsubishi Outlander", "Subaru Outback", "Hyundai Kona", "Kia Sportage", "Volkswagen Golf"];

    string NewPlate()
    {
        const string letters = "ABCDEFGHJKLMNPQRSTUWXYZ";
        string plate;
        do plate = $"{Pick(letters.ToList())}{Pick(letters.ToList())}{Pick(letters.ToList())}{random.Next(100, 1000)}"; while (!addresses.Add(plate));
        return plate;
    }

    string NewName()
    {
        string name;
        do name = $"{Pick(First)} {Pick(Last)}"; while (!names.Add(name));
        return name;
    }

    string NewAddress()
    {
        string address;
        do address = $"{random.Next(1, 180)} {Pick(Streets)} {Pick(Kinds)}, {Pick(Suburbs)}"; while (!addresses.Add(address));
        return address;
    }

    async Task Sell(DateOnly day)
    {
        var mia = Any(Position.CustomerServiceOfficer);
        await As(mia, Around(day, 9), async desk =>
        {
            var cover = new Cover(desk);
            var product = random.NextDouble() switch { < .6 => Product.House, < .78 => Product.Contents, _ => Product.Car };
            // Contents and car cover often go to people who already have a policy.
            var homes = await desk.Db.Policies.Where(p => p.Product == Product.House && p.EndsOn > day).Select(p => new { p.CustomerId, p.InsuredItem }).ToListAsync();
            var home = homes.Count > 0 && random.NextDouble() < (product == Product.House ? .06 : .6) ? Pick(homes) : null;
            var name = home == null ? NewName() : "";
            var customer = home?.CustomerId ?? await cover.AddCustomer(new(name, new string(name.ToLowerInvariant().Where(c => char.IsLetter(c) || c == ' ').ToArray()).Replace(' ', '.') + "@customer.example", "Not a real number", true, Guid.NewGuid()));
            var roll = random.NextDouble();
            var starts = day.AddDays(random.Next(12, 30));
            var flood = random.NextDouble() switch { < .04 => FloodRisk.High, < .07 => FloodRisk.Unknown, < .25 => FloodRisk.Some, _ => FloodRisk.None };
            var use = random.NextDouble() switch { < .02 => Occupancy.Empty, < .22 => Occupancy.Tenant, _ => Occupancy.Owner };
            var claims = random.NextDouble() < .2 ? 1 : 0;
            var excess = Pick([500m, 500m, 750m, 1_000m, 1_000m, 2_000m]);
            var quote = await cover.AddQuote(product switch
            {
                Product.Car => new(Guid.NewGuid(), QuoteKind.New, customer, random.Next(2004, day.Year + 1), claims, 500m * random.Next(10, roll > .97 ? 190 : 110), excess, starts, Pick(Cars),
                    Product: product, Registration: NewPlate(), YoungestDriver: roll < .04 ? random.Next(17, 21) : random.Next(21, 75), BusinessUse: random.NextDouble() < .12, ParkedOnStreet: random.NextDouble() < .3, Modified: random.NextDouble() < .03),
                Product.Contents => new(Guid.NewGuid(), QuoteKind.New, customer, 0, claims, 5_000m * random.Next(5, roll > .96 ? 45 : 25), excess, starts, home?.InsuredItem ?? NewAddress(), FloodRisk: flood, Occupancy: use, Product: product, Alarm: random.NextDouble() < .3),
                _ => new(Guid.NewGuid(), QuoteKind.New, customer, roll < .06 ? random.Next(1905, 1940) : random.Next(1950, day.Year), claims,
                    10_000m * random.Next(42, random.NextDouble() < .1 ? 165 : 99), excess, starts, NewAddress(),
                    Construction: roll > .96 ? Construction.Other : Pick([Construction.Timber, Construction.Timber, Construction.Brick, Construction.Concrete]), FloodRisk: flood, Occupancy: use),
            });
            await Follow(quote, day, .8);
        });
    }

    /// <summary>What happens to a quote after it is prepared: an underwriter if it needs one, then the customer.</summary>
    async Task Follow(int quote, DateOnly day, double chance)
    {
        await using var db = new Db(options);
        var status = await db.Quotes.Where(q => q.Id == quote).Select(q => q.Status).FirstAsync();
        if (status == QuoteStatus.Referred)
        {
            Later(day, 1, 4, async on =>
            {
                await using var read = new Db(options);
                var sum = await read.Quotes.Where(q => q.Id == quote).Select(q => q.SumInsured).FirstAsync();
                var who = sum > 1_500_000m ? Any(Position.HeadOfUnderwriting) : sum > 1_000_000m ? Pick(staff.Where(e => e.Name is "Priya Shah" or "Hana Sato").ToList()) : Any(Position.Underwriter);
                var accept = random.NextDouble() < .82;
                await As(who, Around(on, 10), desk => new Cover(desk).Decide(quote, accept
                    ? new(true, "The risk is acceptable on these terms.", Pick([0m, 5m, 10m, 15m]), null, random.NextDouble() < .3 ? "Gutters and drains must be cleared every year." : null)
                    : new(false, "The risk is outside what we cover for this house.")));
                if (accept) Later(on, 1, 6, d => Answer(quote, d, chance));
            });
        }
        else Later(day, 1, 9, d => Answer(quote, d, chance));
    }

    Task Answer(int quote, DateOnly day, double chance)
    {
        var yes = random.NextDouble() < chance;
        // Some customers never answer, so the offer simply runs out.
        if (!yes && random.NextDouble() < .5) return Task.CompletedTask;
        return As(Any(Position.CustomerServiceOfficer), Around(day, 11), desk => yes
            ? new Cover(desk).Accept(quote, new(true, Pick(["The customer agreed by phone.", "The customer agreed by email.", "The customer agreed in writing."])))
            : new Cover(desk).Withdraw(quote, new(Pick(["The customer chose another insurer.", "The customer decided not to go ahead.", "The purchase of the house fell through."]))));
    }

    async Task Renewals(DateOnly day)
    {
        List<(int Id, int Customer, decimal Sum, decimal Excess)> ending;
        await using (var db = new Db(options))
        {
            var (from, to) = (day.AddDays(24), day.AddDays(24 + (day.DayOfWeek == DayOfWeek.Friday ? 3 : 1)));
            ending = (await db.Policies.AsNoTracking().Include(p => p.Versions).Where(p => p.CancelledAt == null && p.EndsOn >= from && p.EndsOn < to && db.Quotes.Any(q => q.PolicyId == p.Id)).ToListAsync())
                .Select(p => (p.Id, p.CustomerId, p.Latest.SumInsured, p.Latest.Excess)).ToList();
        }
        foreach (var p in ending)
            await Try(() => As(Any(Position.CustomerServiceOfficer), Around(day, 13), async desk =>
            {
                var risk = await desk.Db.Quotes.AsNoTracking().Where(q => q.PolicyId == p.Id && q.Status == QuoteStatus.Accepted).OrderByDescending(q => q.Id).FirstAsync();
                var known = await desk.Db.Claims.CountAsync(c => c.Policy.CustomerId == p.Customer);
                var sum = Math.Min(CoverRules.Ranges[risk.Product].Highest, Math.Round(p.Sum * (risk.Product == Product.Car ? .9m : 1 + random.Next(2, 7) / 100m) / 500) * 500);
                await Follow(await new Cover(desk).AddQuote(new(Guid.NewGuid(), QuoteKind.Renewal, p.Customer, risk.YearBuilt, Math.Max(known, risk.DeclaredClaims), sum, p.Excess, null, null, p.Id, risk.Construction, risk.FloodRisk, risk.Occupancy,
                    YoungestDriver: risk.YoungestDriver + 1, BusinessUse: risk.BusinessUse, ParkedOnStreet: risk.ParkedOnStreet, Modified: risk.Modified, Alarm: risk.Alarm)), day, .9);
            }));
    }

    // ---------- claims ----------

    record Story(string What, string Areas, string Cause, bool Water, int Typical, bool Police = false);
    static readonly Story[] Stories =
    [
        new("A pipe burst behind the shower and water spread under the floor.", "Bathroom and hallway floor", "Burst pipe", true, 7_800),
        new("Water came through the ceiling during heavy rain.", "Living room ceiling and carpet", "Storm damage to the roof", true, 6_200),
        new("Strong wind lifted part of the roof.", "Roof and one bedroom", "Storm", false, 11_500),
        new("The dishwasher hose split overnight and flooded the kitchen.", "Kitchen cabinets and floor", "Failed appliance hose", true, 5_400),
        new("A tree branch fell on the garage.", "Garage roof and door", "Fallen tree", false, 8_300),
        new("A pan caught fire on the stove. The fire was put out quickly.", "Kitchen walls and range hood", "Cooking fire", false, 16_500),
        new("Someone broke a ground floor window to get in.", "Laundry window and door frame", "Attempted burglary", false, 1_900),
        new("A car reversed into the front fence and wall.", "Front fence and brick wall", "Vehicle impact", false, 3_700),
        new("The hot water cylinder leaked into the room below.", "Utility room and ceiling below", "Failed hot water cylinder", true, 6_900),
        new("Surface water entered the ground floor after the drains overflowed.", "Ground floor rooms", "Flooding", true, 28_000),
    ];

    static readonly Story[] CarStories =
    [
        new("The customer hit another car while reversing in a car park.", "Rear bumper and one door", "Collision", false, 7_500), new("Another driver ran into the back of the car at the lights.", "Rear bumper and boot", "Collision", false, 9_800),
        new("A stone from a truck cracked the windscreen.", "Windscreen", "Broken windscreen", false, 1_600), new("The car was stolen overnight and found damaged two days later.", "Ignition, front door and interior", "Theft", false, 14_000, true),
        new("Hail dented the roof and bonnet.", "Roof and bonnet", "Hail", false, 8_200),
    ];
    static readonly Story[] ContentsStories =
    [
        new("Someone broke in while the family was away and took electronics and jewellery.", "Laptops, a camera and jewellery", "Burglary", false, 13_500, true), new("A washing machine hose split and soaked the furniture.", "Sofa, rug and two beds", "Failed appliance hose", true, 8_800),
        new("Smoke from a small kitchen fire damaged clothes and curtains.", "Curtains, clothes and small appliances", "Cooking fire", false, 7_200),
    ];

    async Task Report(DateOnly day)
    {
        await As(Any(Position.CustomerServiceOfficer), Around(day, 9), async desk =>
        {
            var policies = await desk.Db.Policies.AsNoTracking().Where(p => p.StartsOn <= day && p.EndsOn > day && p.EndsOn > p.StartsOn && desk.Db.Claims.Count(c => c.PolicyId == p.Id) < 2).Select(p => new { p.Id, p.StartsOn, p.Product }).OrderBy(p => p.Id).ToListAsync();
            if (policies.Count == 0) return;
            var policy = Pick(policies);
            var (story, loss) = (Pick(policy.Product switch { Product.Car => CarStories, Product.Contents => ContentsStories, _ => Stories }), day.AddDays(-random.Next(0, 7)));
            // Now and then the loss is from before the cover started, which the system sends to an independent review.
            if (loss < policy.StartsOn && random.NextDouble() < .7) loss = policy.StartsOn;
            var id = await new ClaimActions(desk).Register(new(Guid.NewGuid(), policy.Id, loss, story.What, story.Areas, Pick(["Phone", "Email", "Email"]), story.Cause, story.Water, story.Water && policy.Product == Product.House && random.NextDouble() < .6, PoliceReport: story.Police));
            var size = story.Typical * .24 * Math.Exp((random.NextDouble() + random.NextDouble() + random.NextDouble() - 1.5) * 1.15);
            if (policy.Product == Product.House && random.NextDouble() < .015) size *= 5;
            amounts[id] = Math.Max(250, Math.Round((decimal)size / 10) * 10 + Pick([0m, 0m, 0m, 4.5m, 7.25m]));
            worked.Add((desk.Me.Id, day, id, 30, "Took the first report"));
        });
    }

    /// <summary>Each Claims and Finance Officer is away for one week every half year, booked two weeks before. Two breaks reach past today.</summary>
    async Task Leave(DateOnly day, DateOnly today)
    {
        (string Who, string Cover, int From, int Days)[] plan =
        [
            ("Liam Walker", "Ana Reid", -318, 7), ("Jack Murray", "Manaia Parata", -290, 7), ("Noah Bennett", "Ella Fonoti", -275, 7), ("Sophie Tan", "Ethan Brooks", -255, 7), ("Zara Khan", "Jack Murray", -234, 7),
            ("Ana Reid", "Liam Walker", -213, 7), ("Ethan Brooks", "Sophie Tan", -185, 7), ("Manaia Parata", "Zara Khan", -160, 7), ("Ella Fonoti", "Ravi Patel", -140, 7), ("Liam Walker", "Ethan Brooks", -120, 7),
            ("Sophie Tan", "Liam Walker", -92, 7), ("Ravi Patel", "Noah Bennett", -75, 7), ("Jack Murray", "Zara Khan", -57, 7), ("Ana Reid", "Ethan Brooks", -36, 7), ("Zara Khan", "Manaia Parata", -2, 8), ("Sophie Tan", "Liam Walker", 7, 8),
        ];
        foreach (var p in plan)
        {
            var (from, booked) = (today.AddDays(p.From), today.AddDays(p.From - 14));
            while (!CostRules.IsWorkday(booked)) booked = booked.AddDays(-1);
            var who = staff.First(e => e.Name == p.Who);
            if (day == booked) await Try(() => As(who, At(day, 16.5), desk => new Staffing(desk).SetAway(new(from, from.AddDays(p.Days - 1), staff.First(e => e.Name == p.Cover).Id))));
            // On the first working day away a manager moves what was not finished before it.
            if (day >= from && day < from.AddDays(p.Days) && !away.Contains((who.Id, from)))
            {
                away.Add((who.Id, from));
                await Try(() => As(staff.First(e => e.Id == who.ManagerId), At(day, 8.6), async desk =>
                {
                    if (await desk.Db.Absences.Where(a => a.EmployeeId == who.Id && a.From == from && a.CancelledAt == null).Select(a => (int?)a.Id).FirstOrDefaultAsync() is { } id) await new Staffing(desk).MoveLeft(id);
                }));
            }
        }
    }

    readonly HashSet<(int, DateOnly)> away = [];

    async Task WorkThroughTasks(DateOnly day, int hour)
    {
        List<WorkTask> open;
        HashSet<int> gone;
        await using (var db = new Db(options)) open = await db.Tasks.AsNoTracking().Where(t => t.Status == WorkTaskStatus.Open && t.AssigneeId != null).OrderBy(t => t.Id).ToListAsync();
        await using (var db = new Db(options)) gone = [.. await db.Absences.Where(a => a.CancelledAt == null && a.From <= day && a.Until >= day).Select(a => a.EmployeeId).ToListAsync()];
        foreach (var t in open)
        {
            if (!ready.TryGetValue(t.Id, out var on))
            {
                var due = DateOnly.FromDateTime(t.DueAt.AddHours(12).DateTime);
                var slow = random.NextDouble() < (t.Kind is TaskKind.ReviewClaim or TaskKind.CollectEvidence ? .14 : .07);
                ready[t.Id] = on = slow ? due.AddDays(random.Next(1, 5)) : day.AddDays(random.Next(0, Math.Max(1, due.DayNumber - day.DayNumber + 1)));
            }
            if (on > day || gone.Contains(t.AssigneeId!.Value)) continue;
            var who = staff.First(e => e.Id == t.AssigneeId);
            // Nobody can finish a task before it exists. Work that arrives later the same day is done after it arrives.
            var at = Around(day, hour);
            if (at <= t.CreatedAt) at = t.CreatedAt.AddMinutes(random.Next(5, 40));
            await Try(() => As(who, at, desk => Do(desk, t, day)));
        }
    }

    async Task Do(Desk desk, WorkTask t, DateOnly day)
    {
        var (claims, payments, costs) = (new ClaimActions(desk), new PaymentActions(desk), new Costs(desk));
        var c = (await new Db(options).Claims.AsNoTracking().Include(c => c.Policy).Include(c => c.Evidence).Include(c => c.Payments).Include(c => c.Proposals).Include(c => c.Reviews).AsSplitQuery().FirstAsync(c => c.Id == t.ClaimId));
        var minutes = 30;
        switch (t.Kind)
        {
            case TaskKind.ReviewClaim:
                var missing = c.Evidence.Where(e => e.Status == EvidenceStatus.Outstanding).ToList();
                minutes = random.Next(4, 13) * 15;
                if (missing.Count > 0 && random.NextDouble() < .45)
                {
                    await claims.RequestEvidence(c.Id, new(CostRules.NextWorkday(day.AddDays(random.Next(4, 18)))));
                    if (random.NextDouble() < .06) await claims.Raise(c.Id, new(Pick([HoldReason.InconsistentEvidence, HoldReason.DisputedCause, HoldReason.SuspectedIrregularity]), "The photographs and the written report do not describe the same damage."));
                    break;
                }
                foreach (var e in missing) await claims.UpdateEvidence(c.Id, e.Id, new(EvidenceStatus.Received, "Received by email."));
                if (random.NextDouble() < .35)
                {
                    var (supplier, what, cost) = c.Policy.Product == Product.Car ? ("Tasman Auto Assessors", "Damage assessment", 260m) : Pick([("Kowhai Loss Assessors", "Site visit and assessment report", 420m), ("Harbour Building Reports", "Building report", 560m), ("Tui Plumbing", "Leak detection", 285m), ("Southern Drying Services", "Moisture readings and drying", 690m)]);
                    await costs.AddFee(c.Id, new(Guid.NewGuid(), supplier, $"INV-{10_000 + c.Id * 3 + random.Next(3)}", what, cost + random.Next(-8, 30) * 10, day));
                    // If the first manager may not decide it, another one tries a day later.
                    async Task Decide(DateOnly d)
                    {
                        try
                        {
                            await As(Any(Position.ClaimsManager), Around(d, 15), async desk2 =>
                            {
                                var fee = await desk2.Db.Fees.Where(f => f.ClaimId == c.Id && f.Status == FeeStatus.Waiting).Select(f => f.Id).FirstAsync();
                                await new Costs(desk2).DecideFee(c.Id, fee, new(random.NextDouble() < .95, "Checked against the work ordered."));
                            });
                        }
                        catch (RuleException) { Later(d, 1, 2, Decide); }
                    }
                    Later(day, 1, 5, Decide);
                }
                var amount = Math.Min(amounts[c.Id], 400_000m);
                if (random.NextDouble() < .1 && c.Payments.Count == 0) await claims.Propose(c.Id, new(ProposalKind.Decline, Pick(["The damage happened gradually, which the policy does not cover.", "The cause is wear and tear, which the policy does not cover."]), amount));
                else await claims.Propose(c.Id, new(ProposalKind.Settlement, "Matches the repair estimate less the excess.", amount, amount + 500, false, $"PAYEE-{4000 + c.PolicyId}"));
                break;
            case TaskKind.CollectEvidence:
                minutes = random.Next(1, 5) * 15;
                foreach (var e in c.Evidence.Where(e => e.Status == EvidenceStatus.Outstanding)) await claims.UpdateEvidence(c.Id, e.Id, new(EvidenceStatus.Received, "Received after a reminder."));
                break;
            case TaskKind.IndependentReview:
                minutes = random.Next(6, 17) * 15;
                await claims.Clear(c.Id, t.SubjectId, new("The documents were compared and the difference is explained.", null));
                break;
            case TaskKind.DecideClaim:
                minutes = random.Next(2, 7) * 15;
                if (random.NextDouble() < .05) await claims.Return(c.Id, t.SubjectId, new("Explain how the amount was worked out."));
                else await claims.Decide(c.Id, t.SubjectId, new("The evidence supports this decision."));
                break;
            case TaskKind.CustomerReview:
                minutes = random.Next(6, 17) * 15;
                await claims.CompleteReview(c.Id, t.SubjectId, random.NextDouble() < .7 ? new(ReviewOutcome.Upheld, "The first decision was right.") : new(ReviewOutcome.Reopened, "New evidence shows a sudden cause."));
                break;
            case TaskKind.PreparePayment:
                var approved = c.Proposals.First(p => p.Id == t.SubjectId).Amount!.Value;
                var failed = c.Payments.FirstOrDefault(f => f.Status == PaymentStatus.Failed && !c.Payments.Any(p => p.ReplacesId == f.Id && p.Status != PaymentStatus.Cancelled));
                await payments.Prepare(c.Id, new(Guid.NewGuid(), AuthorityRules.Available(approved, c.Payments), random.NextDouble() < .03, failed?.Id, failed == null ? null : "The bank corrected its record."));
                break;
            case TaskKind.ResolveHeldPayment: await payments.Resolve(c.Id, t.SubjectId, new("Confirmed by calling the number already on file.")); break;
            case TaskKind.ReleasePayment when desk.Me.Position == Position.FinanceManager && c.Payments.First(p => p.Id == t.SubjectId) is { Escalated: false } p && (p.EscalationReason != "" || c.CurrentApproval!.Amount > AuthorityRules.ReleaseCeiling):
                await payments.Escalate(c.Id, t.SubjectId, new("The approved total is above what a Finance Manager may release."));
                break;
            case TaskKind.ReleasePayment: await payments.Release(c.Id, t.SubjectId, new("Approval, payee and balance were checked.")); break;
            case TaskKind.ConfirmPaymentResult:
                var unknown = c.Payments.First(p => p.Id == t.SubjectId).Status == PaymentStatus.Unknown;
                await payments.Result(c.Id, t.SubjectId, unknown || random.NextDouble() < .95 ? new(PaymentStatus.Paid, "Simulated bank confirmation.") : new(Pick([PaymentStatus.Failed, PaymentStatus.Unknown]), "Simulated bank response."));
                break;
            case TaskKind.ReconcilePayments: await payments.Reconcile(c.Id, new("Compared with the simulated bank record.")); break;
            case TaskKind.NotifyAndClose:
                if (c.Status == ClaimStatus.Declined && c.Reviews.Count == 0 && random.NextDouble() < .3) await claims.RequestReview(c.Id, new("The customer says the damage was sudden."));
                else await claims.Close(c.Id, new("Told by email, with a copy of the decision."));
                break;
        }
        worked.Add((desk.Me.Id, day, c.Id, minutes, Pick(["Worked on the claim", "Claim file and calls", "Checked documents"])));
    }

    // ---------- month end ----------

    /// <summary>On the first working day Finance posts last month and closes it. Bills that arrive after that show how a refused batch is put right.</summary>
    async Task MonthEnd(DateOnly day)
    {
        var last = CostRules.MonthOf(day).AddDays(-1);
        var (officer, manager) = (Any(Position.FinanceOfficer), Any(Position.FinanceManager));
        var batch = 0;
        await Try(() => As(officer, At(day, 9), async desk => batch = await new Ledger(desk).Prepare(new(last))));
        if (batch == 0) return;
        await As(manager, At(day, 10), desk => new Ledger(desk).Send(batch));
        await using (var db = new Db(options))
            if (await db.LedgerBatches.AnyAsync(b => b.Id == batch && b.Status == BatchStatus.Rejected))
            {
                await As(officer, At(day, 11), desk => new Ledger(desk).MoveDates(batch));
                await As(manager, At(day, 12), desk => new Ledger(desk).Send(batch));
            }
        await Try(() => As(staff.First(e => e.Position == Position.HeadOfFinance), At(day, 15), desk => new Ledger(desk).Close(new(CostRules.MonthOf(last)))));
    }

    // ---------- budgets, hours and the days ahead ----------

    async Task Budgets(DateOnly day)
    {
        var sarah = staff.First(e => e.Position == Position.HeadOfFinance);
        foreach (var group in staff.GroupBy(e => e.DepartmentId))
        {
            var month = group.Sum(e => CostRules.HourlyCost(e.Position)) * 7.6m * 21;
            var fees = group.Any(e => e.Position == Position.HeadOfClaims) ? 4_500m : 0;
            await As(sarah, At(day, 9), desk => new Costs(desk).SetBudget(new(group.Key, CostRules.MonthOf(day), Math.Round((month + fees) * (decimal)(.98 + random.NextDouble() * .08) / 500) * 500, "Budget for the year.")));
        }
    }

    /// <summary>A full timesheet for everyone. Claim work comes from what they really did, and the rest is other work.</summary>
    async Task Hours(DateOnly from, DateOnly today)
    {
        await using var db = new Db(options);
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        var byDay = worked.ToLookup(w => (w.Employee, w.Day));
        var days = await db.Absences.AsNoTracking().Where(a => a.CancelledAt == null).ToListAsync();
        foreach (var e in staff)
        {
            var rate = CostRules.HourlyCost(e.Position);
            for (var day = from; day < today; day = day.AddDays(1))
            {
                var claims = byDay[(e.Id, day)].ToList();
                if (!CostRules.IsWorkday(day) || days.Any(a => a.EmployeeId == e.Id && a.Includes(day)) || claims.Count == 0 && random.NextDouble() < .06) continue;
                var time = new TimeOnly(8, 30);
                void Entry(int minutes, int? claim, string note)
                {
                    while (minutes > 0)
                    {
                        if (time >= new TimeOnly(12, 30) && time < new TimeOnly(13, 0)) time = new(13, 0);
                        var part = time < new TimeOnly(12, 30) ? Math.Min(minutes, CostRules.Minutes(time, new(12, 30))) : minutes;
                        if (time.Hour >= 21) return;
                        db.TimeEntries.Add(new() { RequestId = Guid.NewGuid(), EmployeeId = e.Id, DepartmentId = e.DepartmentId, ClaimId = claim, Date = day, Start = time, Finish = time.AddMinutes(part), Minutes = part, Note = note, HourlyCost = rate, RecordedAt = At(day, 21.5) });
                        time = time.AddMinutes(part);
                        minutes -= part;
                    }
                }
                foreach (var g in claims.GroupBy(c => c.Claim)) Entry(g.Sum(x => x.Minutes), g.Key, g.First().Note);
                var left = random.Next(28, 33) * 15 - claims.Sum(c => c.Minutes);
                // Claims people stay longer in the wet week and now and then after it. About two thirds of it was agreed beforehand.
                if (e.Position == Position.ClaimsOfficer && random.NextDouble() < (day.DayNumber - from.DayNumber is >= 200 and < 212 ? .6 : .04))
                {
                    var extra = random.Next(2, 7) * 30;
                    left = Math.Max(left, 480 - claims.Sum(c => c.Minutes)) + extra;
                    if (random.NextDouble() < .66)
                        db.Overtime.Add(new() { EmployeeId = e.Id, Date = day, Hours = extra / 60m, Reason = "More claims than usual are due.", Alternatives = "Other officers are also full.", RequestedAt = At(day, 9), Status = OvertimeStatus.Approved, ApprovedHours = extra / 60m, From = new(17, 0), To = new TimeOnly(17, 0).AddMinutes(extra), DecidedById = e.ManagerId, DecidedAt = At(day, 11), DecisionReason = "Agreed for today." });
                }
                if (left > 0) Entry(left, null, Pick(["Team work and messages", "Calls, email and planning", "Meetings and filing"]));
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>Meetings and requests that are still open, so the workload pages have something to answer.</summary>
    async Task NextDays(DateOnly today)
    {
        var day = today.AddDays(-1);
        while (!CostRules.IsWorkday(day)) day = day.AddDays(-1);
        Work On(Desk desk) => new(desk, new ClaimActions(desk), new Staffing(desk));
        foreach (var e in staff.Where(e => e.Position != Position.SystemAdministrator))
            await Try(() => As(e, At(day, 16), async desk =>
            {
                for (var d = CostRules.NextWorkday(today.AddDays(-1)); d < today.AddDays(14); d = CostRules.NextWorkday(d))
                    if (d.DayOfWeek == DayOfWeek.Tuesday) await On(desk).AddCommitment(new(CommitmentKind.Meeting, "Team meeting", d, new(9, 0), new(10, 0)));
                    else if (d.DayOfWeek == DayOfWeek.Thursday && random.NextDouble() < .3) await On(desk).AddCommitment(new(CommitmentKind.Training, "Training", d, new(13, 0), new(16, 0)));
            }));
        foreach (var name in new[] { "Liam Walker", "Sophie Tan" })
            await Try(() => As(staff.First(e => e.Name == name), At(day, 16), desk => On(desk).RequestOvertime(new(CostRules.NextWorkday(today), 2, "Two reviews are due on the same day.", "Moving one of them to next week."))));
        foreach (var name in new[] { "Liam Walker", "Ana Reid", "Ethan Brooks", "Jack Murray", "Zara Khan" })
            await Try(() => As(staff.First(e => e.Name == name), At(day, 16.2), async desk =>
            {
                if (await desk.Db.Concerns.CountAsync() >= 2) return;
                var task = await desk.Db.Tasks.Where(t => t.AssigneeId == desk.Me.Id && t.Status == WorkTaskStatus.Open).OrderBy(t => t.DueAt).Select(t => (int?)t.Id).FirstOrDefaultAsync();
                if (task is { } id) await On(desk).RaiseConcern(new(id, ConcernKind.TooMuchWork, "I have several reviews due in the same two days.", "Move this one to next week."));
            }));
    }
}
