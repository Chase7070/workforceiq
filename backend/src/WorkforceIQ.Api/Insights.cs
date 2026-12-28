using System.Text;
using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

/// <summary>Unit is count, money or days. Kind is columns, line or rows. The page draws it and always offers the same numbers as a table.</summary>
public record Chart(string Title, string Kind, string Unit, IReadOnlyList<string> Labels, IReadOnlyList<Series> Series, string Note);
public record Series(string Name, IReadOnlyList<decimal> Values);

/// <summary>The home page figures and the charts. Each job only gets what its reports or lists already allow.</summary>
public class Insights(Desk desk)
{
    record Figure(string Name, string Value, string Note, string? Link = null);
    Db Db => desk.Db;

    // ---------- lists behind the home page figures ----------

    /// <summary>A figure and the list it opens use the same filter, so they always agree.</summary>
    public static IQueryable<Claim> Pick(IQueryable<Claim> from, string show, Desk desk)
    {
        var (me, month) = (desk.Me.Id, Desk.StartOf(CostRules.MonthOf(desk.Today)));
        return show switch
        {
            "open" => from.Where(c => c.Status != ClaimStatus.Closed),
            "mine" => from.Where(c => c.OfficerId == me && c.Status != ClaimStatus.Closed),
            "mine-closed" => from.Where(c => c.OfficerId == me && c.ClosedAt >= month),
            "month" => from.Where(c => c.CreatedAt >= month),
            "held" => from.Where(c => c.Holds.Any(h => h.ClearedAt == null)),
            "paying" => from.Where(c => c.Payments.Any(p => p.Status != PaymentStatus.Paid && p.Status != PaymentStatus.Failed && p.Status != PaymentStatus.Cancelled)),
            _ => throw Refuse.Missing(),
        };
    }

    public static IQueryable<Quote> Pick(IQueryable<Quote> from, string show, Desk desk)
    {
        var today = desk.Today;
        return show switch
        {
            "offered" => from.Where(q => q.Status == QuoteStatus.Ready && q.StartsOn >= today && q.ValidUntil >= today),
            "referred" => from.Where(q => q.Status == QuoteStatus.Referred && q.StartsOn >= today),
            _ => throw Refuse.Missing(),
        };
    }

    // ---------- home ----------

    public async Task<object> Home()
    {
        var me = desk.Me;
        var today = desk.Today;
        var month = Desk.StartOf(CostRules.MonthOf(today));
        var figures = new List<Figure>();
        var charts = new List<Chart>();
        void Add(string name, object value, string note, string? link = null) => figures.Add(new(name, $"{value}", note, link));

        async Task Mine()
        {
            var due = await Db.Tasks.Where(t => t.Status == WorkTaskStatus.Open && t.AssigneeId == me.Id).Select(t => t.DueAt).ToListAsync();
            Add("My open tasks", due.Count, due.Count(d => d < desk.Now) is var late and > 0 ? $"{late} overdue" : "None overdue");
        }
        async Task Policies()
        {
            Add("Policies in force", (await InForce(today)).Count.ToString("#,##0"), "Covering something today");
            Add("Yearly premium", Short((await InForce(today)).Premium), "For the policies in force");
        }

        switch (me.Position)
        {
            case Position.CustomerServiceOfficer:
                Add("Offers waiting for customers", await Pick(Db.Quotes, "offered", desk).CountAsync(), "Still open today", "/quotes?show=offered");
                Add("Renewals due", await Cover.Ending(Db, today).CountAsync(), $"In the next {CoverRules.RenewalWindowDays} days", "/renewals");
                Add("Claims registered", await Pick(Db.Claims, "month", desk).CountAsync(), "This month", "/claims?show=month");
                charts.Add(await Quotes());
                break;
            case Position.ClaimsOfficer:
                await Mine();
                Add("My open claims", await Pick(Db.Claims, "mine", desk).CountAsync(), "Where I am the claims contact", "/claims?show=mine");
                Add("Closed", await Pick(Db.Claims, "mine-closed", desk).CountAsync(), "My claims this month", "/claims?show=mine-closed");
                charts.Add(await Stages(c => c.OfficerId == me.Id, "My open claims by stage"));
                break;
            case Position.ClaimsManager or Position.HeadOfClaims:
                Add("Open claims", await Pick(Db.Claims, "open", desk).CountAsync(), "Everything that is not closed", "/claims?show=open");
                Add("On hold", await Pick(Db.Claims, "held", desk).CountAsync(), "Waiting for an independent review", "/claims?show=held");
                Add("Overdue tasks", await Db.Tasks.CountAsync(t => t.Status == WorkTaskStatus.Open && t.DueAt < desk.Now && t.Assignee!.DepartmentId == me.DepartmentId), "In Claims, as of now");
                await Mine();
                charts.Add(await Stages(c => true, "Open claims by stage"));
                charts.Add(await Claims());
                break;
            case Position.FinanceOfficer or Position.FinanceManager or Position.HeadOfFinance:
                await Mine();
                var open = await Db.Payments.Where(p => p.Status != PaymentStatus.Paid && p.Status != PaymentStatus.Failed && p.Status != PaymentStatus.Cancelled).Select(p => p.Amount).ToListAsync();
                Add("Payments still open", open.Count, $"{Words.Money(open.Sum())} in total", "/claims?show=paying");
                Add("Settlements paid", Short(await Db.Payments.Where(p => p.Status == PaymentStatus.Paid && p.ResultAt >= month).SumAsync(p => p.Amount)), "This month, simulated");
                charts.Add(me.Position == Position.FinanceOfficer ? await Settled() : await PremiumAndClaims());
                break;
            case Position.Underwriter or Position.HeadOfUnderwriting:
                Add("Quotes to decide", await Pick(Db.Quotes, "referred", desk).CountAsync(), "With underwriting now", "/quotes?show=referred");
                Add("Decided", await Db.Quotes.CountAsync(q => q.DecidedAt >= month), "By underwriters this month");
                await Policies();
                charts.Add(await Quotes());
                charts.Add(await Referrals());
                break;
            case Position.ExecutiveApprover:
                await Policies();
                Add("Open claims", await Pick(Db.Claims, "open", desk).CountAsync(), "Everything that is not closed", "/claims?show=open");
                Add("Settlements paid", Short(await Db.Payments.Where(p => p.Status == PaymentStatus.Paid && p.ResultAt >= month).SumAsync(p => p.Amount)), "This month, simulated");
                charts.Add(await PremiumAndClaims());
                charts.Add(await Claims());
                break;
        }
        return new { Figures = figures, Charts = charts };
    }

    /// <summary>The charts on the reports page, for the same people who see the figures there.</summary>
    public async Task<object> Charts()
    {
        var me = desk.Me;
        if (!Reports.CanSee(me)) throw Refuse.Forbidden("Reports are for managers.");
        var charts = new List<Chart>();
        if (AuthorityRules.IsClaims(me.Position)) charts.AddRange([await Claims(), await DaysToClose(), await Causes(), await Ages()]);
        if (CostRules.SeesClaimCost(me.Position)) charts.Add(await PremiumAndClaims());
        if (me.Position is Position.HeadOfUnderwriting or Position.ExecutiveApprover) charts.AddRange([await Quotes(), await Referrals(), await Products()]);
        return new { Charts = charts };
    }

    // ---------- charts over the last twelve months ----------

    List<DateOnly> Months() => Enumerable.Range(-11, 12).Select(n => CostRules.MonthOf(desk.Today).AddMonths(n)).ToList();
    static List<string> Labels(IEnumerable<DateOnly> months) => months.Select(m => m.ToString("MMM yy")).ToList();
    string Unfinished => $"{desk.Today:MMMM} only counts up to today.";
    static string Short(decimal n) => n >= 1_000_000 ? $"NZ${n / 1_000_000:0.0#}M" : n >= 10_000 ? $"NZ${n / 1000:0}K" : Words.Money(n);

    async Task<(int Count, decimal Premium)> InForce(DateOnly day)
    {
        var rows = await Db.Policies.AsNoTracking().Where(p => p.StartsOn <= day && p.EndsOn > day).Select(p => p.Versions.Where(v => v.From <= day).OrderByDescending(v => v.Number).Select(v => v.Premium).First()).ToListAsync();
        return (rows.Count, rows.Sum());
    }

    Series PerMonth(string name, List<DateOnly> months, IEnumerable<(DateTimeOffset At, decimal Value)> events)
    {
        var sums = events.GroupBy(e => CostRules.MonthOf(desk.DayOf(e.At))).ToDictionary(g => g.Key, g => g.Sum(e => e.Value));
        return new(name, months.Select(m => sums.GetValueOrDefault(m)).ToList());
    }

    async Task<Chart> Claims()
    {
        var months = Months();
        var from = Desk.StartOf(months[0]);
        var made = (await Db.Claims.Where(c => c.CreatedAt >= from).Select(c => c.CreatedAt).ToListAsync()).Select(at => (at, 1m));
        var closed = (await Db.Claims.Where(c => c.ClosedAt >= from).Select(c => c.ClosedAt!.Value).ToListAsync()).Select(at => (at, 1m));
        return new("Claims registered and closed", "columns", "count", Labels(months), [PerMonth("Registered", months, made), PerMonth("Closed", months, closed)], Unfinished);
    }

    async Task<Chart> DaysToClose()
    {
        var months = Months();
        var from = Desk.StartOf(months[0]);
        var rows = (await Db.Claims.Where(c => c.ClosedAt >= from).Select(c => new { c.CreatedAt, ClosedAt = c.ClosedAt!.Value }).ToListAsync()).ToLookup(c => CostRules.MonthOf(desk.DayOf(c.ClosedAt)), c => (c.ClosedAt - c.CreatedAt).TotalDays);
        months = months.Where(m => rows[m].Any()).ToList();
        return new("Average days to close a claim", "line", "days", Labels(months), [new("Days", months.Select(m => Math.Round((decimal)rows[m].Average(), 1)).ToList())], "By the month a claim was closed. Months without closed claims are left out.");
    }

    async Task<Chart> Settled()
    {
        var months = Months();
        var from = Desk.StartOf(months[0]);
        var paid = (await Db.Payments.Where(p => p.Status == PaymentStatus.Paid && p.ResultAt >= from).Select(p => new { p.ResultAt, p.Amount }).ToListAsync()).Select(p => (p.ResultAt!.Value, p.Amount));
        return new("Settlements paid", "columns", "money", Labels(months), [PerMonth("Paid", months, paid)], "Simulated payments. " + Unfinished);
    }

    /// <summary>The first question for any insurer: does the premium cover the claims?</summary>
    async Task<Chart> PremiumAndClaims()
    {
        var months = Months();
        var from = months[0];
        var versions = await Db.Policies.AsNoTracking().Include(p => p.Versions).Where(p => p.EndsOn > from && p.EndsOn > p.StartsOn).ToListAsync();
        var end = desk.Today.AddDays(1);
        var paid = (await Settled()).Series[0].Values;
        var earned = months.Select(m => LedgerRules.Earned(versions, m, Min(m.AddMonths(1), end))).ToList();
        var (a, b) = (paid.Sum(), earned.Sum());
        return new("Premium earned and settlements paid", "columns", "money", Labels(months), [new("Premium earned", earned), new("Settlements paid", paid)],
            (b > 0 ? $"Over these months, settlements used NZ${a / b * 100:0} of every NZ$100 of premium. " : "") + Unfinished);
    }

    async Task<Chart> Quotes()
    {
        var months = Months();
        var from = Desk.StartOf(months[0]);
        var made = (await Db.Quotes.Where(q => q.PreparedAt >= from).Select(q => q.PreparedAt).ToListAsync()).Select(at => (at, 1m));
        var sold = (await Db.Quotes.Where(q => q.AcceptedAt >= from).Select(q => q.AcceptedAt!.Value).ToListAsync()).Select(at => (at, 1m));
        return new("Quotes prepared and accepted", "columns", "count", Labels(months), [PerMonth("Prepared", months, made), PerMonth("Accepted", months, sold)], "Includes renewals and changes. " + Unfinished);
    }

    async Task<Chart> Referrals()
    {
        var from = desk.Now.AddYears(-1);
        var reasons = (await Db.Quotes.Where(q => q.PreparedAt >= from && q.ReferralReasons.Count > 0).Select(q => q.ReferralReasons).ToListAsync()).SelectMany(r => r)
            .Select(r => r.StartsWith("The sum insured is above") ? "High sum insured" : r.StartsWith("The customer mentioned") ? "Earlier claims were not mentioned" : r.StartsWith("There were") ? "Three or more earlier claims" : r.TrimEnd('.')).ToList();
        return Ranked("Why quotes went to an underwriter", reasons, "Last twelve months. One quote can have several reasons.");
    }

    async Task<Chart> Products()
    {
        var today = desk.Today;
        var counts = await Db.Policies.Where(p => p.StartsOn <= today && p.EndsOn > today).GroupBy(p => p.Product).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        return new("Policies in force by kind", "rows", "count", ["House", "Contents", "Car"], [new("Policies", Enum.GetValues<Product>().Select(p => (decimal)counts.GetValueOrDefault(p)).ToList())], "As of now.");
    }

    async Task<Chart> Causes()
    {
        var from = desk.Now.AddYears(-1);
        return Ranked("What caused the claims", await Db.Claims.Where(c => c.CreatedAt >= from).Select(c => c.Cause).ToListAsync(), "Claims registered in the last twelve months.");
    }

    /// <summary>The largest ten, and everything else together.</summary>
    static Chart Ranked(string title, List<string> values, string note)
    {
        var groups = values.GroupBy(v => v).Select(g => (g.Key, Count: g.Count())).OrderByDescending(g => g.Count).ThenBy(g => g.Key).ToList();
        if (groups.Count > 10) groups = [.. groups.Take(9), ("Everything else", groups.Skip(9).Sum(g => g.Count))];
        return new(title, "rows", "count", groups.Select(g => g.Key).ToList(), [new("Count", groups.Select(g => (decimal)g.Count).ToList())], note);
    }

    static readonly (ClaimStatus Status, string Name)[] StageNames = [(ClaimStatus.Review, "Under review"), (ClaimStatus.AwaitingEvidence, "Waiting for evidence"), (ClaimStatus.AwaitingDecision, "Waiting for a decision"), (ClaimStatus.Approved, "Approved, with Finance"), (ClaimStatus.Reconciled, "Paid, customer to be told"), (ClaimStatus.Declined, "Declined, customer to be told")];

    async Task<Chart> Stages(System.Linq.Expressions.Expression<Func<Claim, bool>> which, string title)
    {
        var counts = await Db.Claims.Where(which).Where(c => c.Status != ClaimStatus.Closed).GroupBy(c => c.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        return new(title, "rows", "count", StageNames.Select(s => s.Name).ToList(), [new("Claims", StageNames.Select(s => (decimal)counts.GetValueOrDefault(s.Status)).ToList())], "As of now.");
    }

    async Task<Chart> Ages()
    {
        var days = (await Db.Claims.Where(c => c.Status != ClaimStatus.Closed).Select(c => c.CreatedAt).ToListAsync()).Select(at => (desk.Now - at).TotalDays).ToList();
        (string Name, double From, double To)[] groups = [("Up to a week", -1, 7), ("One to two weeks", 7, 14), ("Two weeks to a month", 14, 30), ("More than a month", 30, double.MaxValue)];
        return new("How long open claims have been open", "rows", "count", groups.Select(g => g.Name).ToList(), [new("Claims", groups.Select(g => (decimal)days.Count(d => d > g.From && d <= g.To)).ToList())], "As of now, from the day they were registered.");
    }

    static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;

    // ---------- the records behind a figure ----------

    public record Row(string? Link, IReadOnlyList<string> Cells);
    public record Records(string Title, IReadOnlyList<string> Columns, IReadOnlyList<Row> Rows, bool Cut);
    const int Most = 2000;

    /// <summary>Which figure opens which list. Names of employees are left out, because the reports are not about one person.</summary>
    public static readonly Dictionary<string, string> Behind = new()
    {
        ["New claims"] = "new-claims", ["Closed claims"] = "closed-claims", ["Declined"] = "declined", ["Open now"] = "open-claims", ["On hold now"] = "held-claims",
        ["Quotes prepared"] = "quotes", ["New policies"] = "policies", ["Tasks finished on time"] = "tasks", ["Overdue now"] = "overdue", ["Settlements paid"] = "payments", ["Payments still open"] = "open-payments",
    };

    public async Task<Records> Detail(string what, DateOnly first, DateOnly last)
    {
        var me = desk.Me;
        if (!Reports.CanSee(me)) throw Refuse.Forbidden("Reports are for managers.");
        if (first > last || last > desk.Today || first < last.AddYears(-1)) throw Refuse.Invalid("Choose a period of up to a year that ends today or earlier.");
        var (start, end) = (Desk.StartOf(first), Desk.StartOf(last.AddDays(1)));
        var claims = AuthorityRules.IsClaims(me.Position);
        var money = CostRules.SeesClaimCost(me.Position);
        var business = me.Position is Position.HeadOfUnderwriting or Position.ExecutiveApprover;
        string Day(DateTimeOffset? at) => at == null ? "" : desk.DayOf(at.Value).ToString("yyyy-MM-dd");
        static void Allow(bool yes) { if (!yes) throw Refuse.Forbidden("Your reports do not include this list."); }

        async Task<List<Row>> Claims(IQueryable<Claim> which) => (await which.AsNoTracking().OrderByDescending(c => c.Id).Take(Most + 1)
            .Select(c => new { c.Id, c.Reference, Customer = c.Policy.Customer.Name, c.Policy.InsuredItem, c.Cause, c.Status, c.CreatedAt, c.ClosedAt }).ToListAsync())
            .Select(c => new Row($"/claims/{c.Id}", [c.Reference, c.Customer, c.InsuredItem, c.Cause, StageNames.FirstOrDefault(s => s.Status == c.Status).Name ?? "Closed", Day(c.CreatedAt), Day(c.ClosedAt)])).ToList();
        string[] claimColumns = ["Claim", "Customer", "Insured", "Cause", "Stage now", "Registered", "Closed"];

        async Task<List<Row>> Payments(IQueryable<Payment> which)
        {
            var rows = await which.AsNoTracking().OrderByDescending(p => p.Id).Take(Most + 1).Select(p => new { p.ClaimId, p.Reference, Claim = Db.Claims.First(c => c.Id == p.ClaimId).Reference, p.Amount, p.Status, p.PreparedAt, p.ResultAt }).ToListAsync();
            return rows.Select(p => new Row($"/claims/{p.ClaimId}", [p.Reference, p.Claim, Plain(p.Amount), Spaced($"{p.Status}"), Day(p.PreparedAt), Day(p.ResultAt)])).ToList();
        }
        string[] paymentColumns = ["Payment", "Claim", "Amount NZD", "Status", "Prepared", "Result"];

        async Task<List<Row>> Tasks(IQueryable<WorkTask> which)
        {
            var department = me.Position == Position.ExecutiveApprover ? (int?)null : me.DepartmentId;
            var opens = claims || AuthorityRules.IsFinance(me.Position);
            return (await which.AsNoTracking().Where(t => t.AssigneeId != null && (department == null || t.Assignee!.DepartmentId == department)).OrderByDescending(t => t.Id).Take(Most + 1)
                .Select(t => new { t.ClaimId, t.Title, t.CreatedAt, t.DueAt, t.FinishedAt }).ToListAsync())
                .Select(t => new Row(opens ? $"/claims/{t.ClaimId}" : null, [t.Title, Day(t.CreatedAt), Day(t.DueAt), Day(t.FinishedAt), (t.FinishedAt ?? desk.Now) > t.DueAt ? "Late" : "On time"])).ToList();
        }
        string[] taskColumns = ["Task", "Started", "Due", "Finished", "Result"];

        async Task<List<Row>> Quotes(IQueryable<Quote> which) => (await which.AsNoTracking().OrderByDescending(q => q.Id).Take(Most + 1).Select(q => new { q.Id, q.Reference, q.InsuredItem, q.Kind, q.Status, q.SumInsured, q.Premium, q.PreparedAt, q.AcceptedAt }).ToListAsync())
            .Select(q => new Row(CoverRules.SeesQuotes(me.Position) ? $"/quotes/{q.Id}" : null, [q.Reference, q.InsuredItem, $"{q.Kind}", $"{q.Status}", Plain(q.SumInsured), Plain(q.Premium), Day(q.PreparedAt), Day(q.AcceptedAt)])).ToList();
        string[] quoteColumns = ["Quote", "Insured", "Kind", "Status", "Sum insured NZD", "Yearly premium NZD", "Prepared", "Accepted"];

        Allow(what switch { "new-claims" or "closed-claims" or "declined" or "open-claims" or "held-claims" => claims, "quotes" or "policies" => business, "payments" or "open-payments" => money, _ => true });
        var (title, columns, found) = what switch
        {
            "new-claims" => ("New claims", claimColumns, await Claims(Db.Claims.Where(c => c.CreatedAt >= start && c.CreatedAt < end))),
            "closed-claims" => ("Closed claims", claimColumns, await Claims(Db.Claims.Where(c => c.ClosedAt >= start && c.ClosedAt < end))),
            "declined" => ("Claims with a decision to decline", claimColumns, await Claims(Db.Claims.Where(c => c.Proposals.Any(p => p.Kind == ProposalKind.Decline && p.DecidedAt >= start && p.DecidedAt < end && (p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Superseded))))),
            "open-claims" => ("Claims open now", claimColumns, await Claims(Db.Claims.Where(c => c.Status != ClaimStatus.Closed))),
            "held-claims" => ("Claims on hold now", claimColumns, await Claims(Db.Claims.Where(c => c.Holds.Any(h => h.ClearedAt == null)))),
            "quotes" => ("Quotes prepared", quoteColumns, await Quotes(Db.Quotes.Where(q => q.PreparedAt >= start && q.PreparedAt < end))),
            "policies" => ("New policies", quoteColumns, await Quotes(Db.Quotes.Where(q => q.Kind == QuoteKind.New && q.AcceptedAt >= start && q.AcceptedAt < end))),
            "tasks" => ("Finished claim tasks", taskColumns, await Tasks(Db.Tasks.Where(t => t.Status == WorkTaskStatus.Done && t.FinishedAt >= start && t.FinishedAt < end))),
            "overdue" => ("Tasks overdue now", taskColumns, await Tasks(Db.Tasks.Where(t => t.Status == WorkTaskStatus.Open && t.DueAt < desk.Now))),
            "payments" => ("Settlements paid", paymentColumns, await Payments(Db.Payments.Where(p => p.Status == PaymentStatus.Paid && p.ResultAt >= start && p.ResultAt < end))),
            "open-payments" => ("Payments still open", paymentColumns, await Payments(Db.Payments.Where(p => p.Status == PaymentStatus.PendingReview || p.Status == PaymentStatus.OnHold || p.Status == PaymentStatus.Released || p.Status == PaymentStatus.Unknown))),
            _ => throw Refuse.Missing(),
        };
        return new(title, columns, found.Take(Most).ToList(), found.Count > Most);
    }

    static string Plain(decimal n) => n.ToString("0.00");
    static string Spaced(string name) => name switch { "PendingReview" => "Waiting for a check", "OnHold" => "On hold", _ => name };

    /// <summary>Opens in Excel. A cell that starts like a formula gets a quote mark, so text typed by someone can never run as one.</summary>
    public static byte[] Csv(Records r)
    {
        static string Cell(string s)
        {
            if (s.Length > 0 && "=+-@\t\r".Contains(s[0]) && !decimal.TryParse(s, out _)) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        var text = new StringBuilder();
        foreach (var line in r.Rows.Select(x => x.Cells).Prepend(r.Columns)) text.Append(string.Join(",", line.Select(Cell))).Append("\r\n");
        return [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text.ToString())];
    }
}
