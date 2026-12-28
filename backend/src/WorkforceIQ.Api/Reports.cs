using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

/// <summary>Figures for managers. Every figure says what it counts, and none is about one person.</summary>
public class Reports(Desk desk, Work work)
{
    /// <summary>Before is the same figure for the period of equal length just before. Null for figures about today.</summary>
    record Figure(string Name, string Value, string? Before, string Counts) { public string? Detail => Insights.Behind.GetValueOrDefault(Name); }

    public static bool CanSee(Employee e) => AuthorityRules.Reaches(e.Position, Position.ClaimsManager) || e.Position is Position.FinanceManager or Position.HeadOfFinance or Position.HeadOfUnderwriting;

    static string Share(int part, int all) => all == 0 ? "None" : $"{Math.Round(part * 100m / all)}% ({part} of {all})";

    public async Task<object> For(DateOnly? from, DateOnly? to)
    {
        var me = desk.Me;
        if (!CanSee(me)) throw Refuse.Forbidden("Reports are for managers.");
        var last = to ?? desk.Today;
        var first = from ?? last.AddDays(-29);
        if (first > last || last > desk.Today || first < last.AddYears(-1)) throw Refuse.Invalid("Choose a period of up to a year that ends today or earlier.");
        await desk.LoadStaff();
        var days = last.DayNumber - first.DayNumber + 1;
        var (beforeFirst, beforeLast) = (first.AddDays(-days), first.AddDays(-1));
        var parts = new List<object>();

        async Task Part(string title, Func<DateOnly, DateOnly, Task<List<(string Name, string Value, string Counts)>>> flows, List<Figure> now)
        {
            var current = await flows(first, last);
            var before = await flows(beforeFirst, beforeLast);
            parts.Add(new { Title = title, Figures = current.Select((f, i) => new Figure(f.Name, f.Value, before[i].Value, f.Counts)).Concat(now) });
        }

        var db = desk.Db;
        if (me.Position is Position.HeadOfUnderwriting or Position.ExecutiveApprover)
            await Part("Quotes and policies", NewBusiness, [new("Policies in force", $"{await db.Policies.CountAsync(p => p.StartsOn <= desk.Today && p.EndsOn > desk.Today)}", null, "Policies that cover something today.")]);
        if (AuthorityRules.IsClaims(me.Position))
            await Part("Claims", Claims, [
                new("Open now", $"{await db.Claims.CountAsync(c => c.Status != ClaimStatus.Closed)}", null, "All claims that are not closed today."),
                new("On hold now", $"{await db.Claims.CountAsync(c => c.Holds.Any(h => h.ClearedAt == null))}", null, "Claims with an open independent review today."),
            ]);

        // Managers see their own department. The Executive Approver sees everyone.
        var department = me.Position == Position.ExecutiveApprover ? (int?)null : me.DepartmentId;
        var ids = await db.Employees.Where(e => e.Employed && (department == null || e.DepartmentId == department)).Select(e => e.Id).ToListAsync();
        await Part(department == null ? "People, all departments" : $"People in {me.Department.Name}", (a, b) => People(ids, a, b), [
            new("Overdue now", $"{await db.Tasks.CountAsync(t => t.Status == WorkTaskStatus.Open && t.DueAt < desk.Now && t.AssigneeId != null && ids.Contains(t.AssigneeId.Value))}", null, "Open claim tasks past their due time today."),
            new("Too much planned work", $"{await work.Overloaded(ids)} of {ids.Count} people", null, $"People whose claim tasks due in the next {Work.DaysAhead} working days do not fit their available hours."),
        ]);

        if (CostRules.SeesClaimCost(me.Position))
            await Part("Money", Money, [new("Payments still open", Words.Money(await db.Payments.Where(p => p.Status == PaymentStatus.PendingReview || p.Status == PaymentStatus.OnHold || p.Status == PaymentStatus.Released || p.Status == PaymentStatus.Unknown).SumAsync(p => p.Amount)), null, "Prepared, held, released or with an unknown result today.")]);

        return new { From = first, To = last, desk.Today, Before = new { From = beforeFirst, To = beforeLast }, Parts = parts, Steps = await Steps(ids, first, last) };
    }

    static (DateTimeOffset Start, DateTimeOffset End) Times(DateOnly first, DateOnly last) => (Desk.StartOf(first), Desk.StartOf(last.AddDays(1)));

    async Task<List<(string, string, string)>> NewBusiness(DateOnly first, DateOnly last)
    {
        var (start, end) = Times(first, last);
        var quotes = await desk.Db.Quotes.Where(q => q.PreparedAt >= start && q.PreparedAt < end).Select(q => new { q.Status, Referred = q.ReferralReasons.Count > 0 }).ToListAsync();
        var sold = await desk.Db.Quotes.Where(q => q.AcceptedAt >= start && q.AcceptedAt < end).Select(q => q.Kind).ToListAsync();
        return [
            ("Quotes prepared", $"{quotes.Count}", "All quotes prepared in this period, including changes and renewals."),
            ("Needed an underwriter", Share(quotes.Count(q => q.Referred), quotes.Count), "Share of the quotes prepared in this period."),
            ("Accepted so far", Share(quotes.Count(q => q.Status == QuoteStatus.Accepted), quotes.Count), "Share of the quotes prepared in this period that the customer has accepted by today. Recent quotes may still be open."),
            ("New policies", $"{sold.Count(k => k == QuoteKind.New)}", "Issued in this period."),
            ("Renewals", $"{sold.Count(k => k == QuoteKind.Renewal)}", "Agreed in this period."),
        ];
    }

    async Task<List<(string, string, string)>> Claims(DateOnly first, DateOnly last)
    {
        var (start, end) = Times(first, last);
        var closed = await desk.Db.Claims.Where(c => c.ClosedAt >= start && c.ClosedAt < end).Select(c => new { c.CreatedAt, ClosedAt = c.ClosedAt!.Value }).ToListAsync();
        var decided = await desk.Db.Set<Proposal>().Where(p => p.DecidedAt >= start && p.DecidedAt < end && (p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Superseded)).Select(p => p.Kind).ToListAsync();
        return [
            ("New claims", $"{await desk.Db.Claims.CountAsync(c => c.CreatedAt >= start && c.CreatedAt < end)}", "Registered in this period."),
            ("Closed claims", $"{closed.Count}", "Closed in this period, whenever they started."),
            ("Average time to close", closed.Count == 0 ? "None" : $"{closed.Average(c => (c.ClosedAt - c.CreatedAt).TotalDays):0.0} days", "From registration to closing, for claims closed in this period."),
            ("Declined", Share(decided.Count(k => k == ProposalKind.Decline), decided.Count), "Share of all decisions made in this period. A revised settlement counts as a new decision."),
        ];
    }

    async Task<List<(string, string, string)>> People(List<int> ids, DateOnly first, DateOnly last)
    {
        var (start, end) = Times(first, last);
        var done = await desk.Db.Tasks.Where(t => t.Status == WorkTaskStatus.Done && t.FinishedAt >= start && t.FinishedAt < end && t.AssigneeId != null && ids.Contains(t.AssigneeId.Value)).Select(t => t.FinishedAt <= t.DueAt).ToListAsync();
        var minutes = await desk.Db.TimeEntries.Where(e => e.ReplacedAt == null && e.Date >= first && e.Date <= last && ids.Contains(e.EmployeeId)).SumAsync(e => e.Minutes);
        var extra = await work.ExtraTotals(ids, first, last);
        return [
            ("Tasks finished on time", Share(done.Count(x => x), done.Count), "Finished by the due time, out of all claim tasks finished in this period."),
            ("Hours recorded", $"{minutes / 60m:0.##}", "Actual hours entered for this period. Hours nobody entered are missing here."),
            ("Extra hours", $"{extra.Hours:0.##}", "Hours beyond eight on a weekday, and all weekend hours."),
            ("Extra hours without approval", $"{extra.WithoutApproval:0.##}", "The part above what a manager approved for that day."),
        ];
    }

    async Task<List<(string, string, string)>> Money(DateOnly first, DateOnly last)
    {
        var (start, end) = Times(first, last);
        var paid = await desk.Db.Payments.Where(p => p.Status == PaymentStatus.Paid && p.ResultAt >= start && p.ResultAt < end).Select(p => new { p.ClaimId, p.Amount }).ToListAsync();
        var staff = await Costs.Staff(desk.Db.TimeEntries.Where(e => e.ClaimId != null && e.Date >= first && e.Date <= last));
        var fees = await desk.Db.Fees.Where(f => f.Status == FeeStatus.Approved && f.IncurredOn >= first && f.IncurredOn <= last).SumAsync(f => f.Amount);
        return [
            ("Settlements paid", Words.Money(paid.Sum(p => p.Amount)), "Simulated payments confirmed as paid in this period."),
            ("Average paid per claim", paid.Count == 0 ? "None" : Words.Money(Math.Round(paid.Sum(p => p.Amount) / paid.Select(p => p.ClaimId).Distinct().Count(), 2)), "For claims with a payment confirmed in this period."),
            ("Cost of handling claims", Words.Money(staff + fees), "Staff time on claims at standard rates, plus approved supplier fees. Settlements are not included."),
        ];
    }

    /// <summary>Which steps take longest, to find where claims wait. Slowest first.</summary>
    async Task<object> Steps(List<int> ids, DateOnly first, DateOnly last)
    {
        var (start, end) = Times(first, last);
        var done = await desk.Db.Tasks.Where(t => t.Status == WorkTaskStatus.Done && t.FinishedAt >= start && t.FinishedAt < end && t.AssigneeId != null && ids.Contains(t.AssigneeId.Value)).Select(t => new { t.Kind, t.CreatedAt, t.DueAt, FinishedAt = t.FinishedAt!.Value }).ToListAsync();
        return done.GroupBy(t => t.Kind).Select(g => new { Step = Name(g.Key), Finished = g.Count(), Days = Math.Round(g.Average(t => (t.FinishedAt - t.CreatedAt).TotalDays), 1), Late = g.Count(t => t.FinishedAt > t.DueAt) }).OrderByDescending(s => s.Days).ThenByDescending(s => s.Finished);
    }

    static string Name(TaskKind kind) => kind switch
    {
        TaskKind.ReviewClaim => "Review the claim", TaskKind.CollectEvidence => "Collect missing evidence", TaskKind.IndependentReview => "Independent review", TaskKind.DecideClaim => "Decide the claim", TaskKind.PreparePayment => "Prepare the payment",
        TaskKind.ResolveHeldPayment => "Resolve a held payment", TaskKind.ReleasePayment => "Check and release the payment", TaskKind.ConfirmPaymentResult => "Confirm the payment result", TaskKind.ReconcilePayments => "Reconcile payments",
        TaskKind.NotifyAndClose => "Tell the customer and close", _ => "Review a decline",
    };
}
