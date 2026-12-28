using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

public static class LedgerRules
{
    /// <summary>An invented chart of accounts, kept to what this app can produce.</summary>
    public static readonly (string Code, string Name)[] Accounts =
    [
        ("090", "Bank"), ("200", "Premium income"), ("500", "Claims expense"), ("510", "Claim handling fees"),
        ("610", "Premiums owed by customers"), ("800", "Suppliers to pay"), ("810", "Claims to pay"), ("830", "Premium paid in advance"),
    ];
    public static string Name(string code) => Accounts.First(a => a.Code == code).Name;

    public static bool Sees(Position p) => AuthorityRules.IsFinance(p) || p == Position.ExecutiveApprover;
    public static bool Prepares(Position p) => p is Position.FinanceOfficer or Position.FinanceManager;
    public static bool Approves(Position p) => p is Position.FinanceManager or Position.HeadOfFinance;

    /// <summary>What the cover given between two days was worth. A cancelled policy earns nothing after its new last day.</summary>
    public static decimal Earned(IEnumerable<InsurancePolicy> policies, DateOnly from, DateOnly to)
    {
        decimal sum = 0;
        foreach (var p in policies)
        {
            if (p.EndsOn <= from || p.StartsOn >= to) continue;
            // Cancelling moves the last day, so the length of the year comes from the first day.
            var term = Math.Max(1, (p.CancelledAt == null ? p.EndsOn : p.StartsOn.AddYears(1)).DayNumber - p.StartsOn.DayNumber);
            var versions = p.Versions.OrderBy(v => v.Number).ToList();
            for (var i = 0; i < versions.Count; i++)
            {
                var start = Math.Max(versions[i].From.DayNumber, from.DayNumber);
                var stop = Math.Min((i + 1 < versions.Count ? versions[i + 1].From : p.EndsOn).DayNumber, Math.Min(p.EndsOn.DayNumber, to.DayNumber));
                if (stop > start) sum += versions[i].Premium * (stop - start) / term;
            }
        }
        return Math.Round(sum, 2, MidpointRounding.AwayFromZero);
    }
}

/// <summary>Stands in for accounting software. It has one rule of its own, the same one real accounts have: a closed month takes no more journals.</summary>
public static class SimulatedAccounts
{
    public static (bool Accepted, string Reply) Post(LedgerBatch batch, DateOnly? closedUntil)
    {
        var late = batch.Entries.Count(e => e.PostOn <= closedUntil);
        return late == 0 ? (true, $"Posted as {batch.Number}.") : (false, $"{(late == 1 ? "One journal is" : $"{late} journals are")} dated in a month that is closed. Nothing in this batch was posted.");
    }
}

/// <summary>
/// The link to the accounts. Journals are worked out from approvals, payments, fees and policies, never typed in.
/// They are only stored when Finance puts them in a batch, so what is still waiting is always up to date.
/// </summary>
public class Ledger(Desk desk)
{
    Db Db => desk.Db;
    Employee Me => desk.Me;

    // ---------- what happened, as journals ----------

    static LedgerEntry Entry(string source, string kind, string reference, string description, DateOnly date, string debit, string credit, decimal amount, int? claim = null) => new()
    {
        Source = source, Kind = kind, Reference = reference, Description = description, Date = date, PostOn = date, ClaimId = claim,
        // A reduction is the same journal the other way round, so amounts are never negative.
        Debit = amount < 0 ? credit : debit, Credit = amount < 0 ? debit : credit, Amount = Math.Abs(amount),
    };

    async Task<List<LedgerEntry>> Waiting()
    {
        var known = (await Db.LedgerEntries.Select(e => e.Source).ToListAsync()).ToHashSet();
        var found = new List<LedgerEntry>();

        // A new approval replaces the total before it, so only the difference is posted.
        foreach (var claim in (await Db.Set<Proposal>().AsNoTracking().Where(p => p.DecidedAt != null && (p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Superseded))
            .Select(p => new { p.Id, p.Reference, p.ClaimId, Claim = Db.Claims.First(c => c.Id == p.ClaimId).Reference, p.Kind, p.Amount, p.DecidedAt }).ToListAsync()).GroupBy(p => p.ClaimId))
        {
            decimal before = 0;
            foreach (var p in claim.OrderBy(p => p.DecidedAt).ThenBy(p => p.Id))
            {
                var now = p.Kind == ProposalKind.Settlement ? p.Amount!.Value : 0;
                found.Add(Entry($"approval:{p.Id}", "Settlements approved", p.Reference, p.Claim, desk.DayOf(p.DecidedAt!.Value), "500", "810", now - before, p.ClaimId));
                before = now;
            }
        }
        foreach (var p in await Db.Payments.AsNoTracking().Where(p => p.Status == PaymentStatus.Paid).Select(p => new { p.Id, p.Reference, p.ClaimId, Claim = Db.Claims.First(c => c.Id == p.ClaimId).Reference, p.Amount, p.ResultAt }).ToListAsync())
            found.Add(Entry($"payment:{p.Id}", "Settlements paid", p.Reference, p.Claim, desk.DayOf(p.ResultAt!.Value), "810", "090", p.Amount, p.ClaimId));

        foreach (var f in await Db.Fees.AsNoTracking().Where(f => f.Status == FeeStatus.Approved || f.Status == FeeStatus.Reversed).Select(f => new { f.Id, f.Invoice, f.Supplier, f.IncurredOn, f.Amount, f.Status, f.ClaimId }).ToListAsync())
        {
            var sent = known.Contains($"fee:{f.Id}");
            // A fee reversed before it was sent never needs to reach the accounts.
            if (f.Status == FeeStatus.Approved) found.Add(Entry($"fee:{f.Id}", "Supplier bills", f.Invoice, f.Supplier, f.IncurredOn, "510", "800", f.Amount, f.ClaimId));
            else if (sent) found.Add(Entry($"fee-back:{f.Id}", "Supplier bills", f.Invoice, $"{f.Supplier}, reversed", desk.Today, "510", "800", -f.Amount, f.ClaimId));
        }

        var accepted = await Db.Quotes.AsNoTracking().Where(q => q.AcceptedAt != null).Select(q => new { q.Id, q.Kind, q.PolicyId, q.Premium, q.Adjustment, q.AcceptedAt, Policy = q.Policy!.Number }).ToListAsync();
        foreach (var q in accepted)
            found.Add(Entry($"quote:{q.Id}", "Premiums charged", q.Policy, q.Kind == QuoteKind.New ? "New policy" : q.Kind == QuoteKind.Renewal ? "Renewal" : "Change to the policy", desk.DayOf(q.AcceptedAt!.Value), "610", "830", q.Kind == QuoteKind.Change ? q.Adjustment ?? 0 : q.Premium));

        var policies = await Db.Policies.AsNoTracking().Include(p => p.Versions).ToListAsync();
        var quoted = accepted.Where(q => q.Kind != QuoteKind.Change).Select(q => q.PolicyId).ToHashSet();
        foreach (var p in policies)
        {
            if (!quoted.Contains(p.Id) && p.StartsOn <= desk.Today) found.Add(Entry($"policy:{p.Id}", "Premiums charged", p.Number, "Policy from before this app", p.StartsOn, "610", "830", p.Versions.MinBy(v => v.Number)!.Premium));
            if (p.CancelledAt is { } at) found.Add(Entry($"cancelled:{p.Id}", "Premiums charged", p.Number, "Cancelled, unused days returned", desk.DayOf(at), "610", "830", -(p.Refund ?? 0)));
        }

        // Premium is only income once the cover was given, so it moves over at the end of each month.
        if (policies.Count > 0)
            for (var m = CostRules.MonthOf(policies.Min(p => p.StartsOn)); m.AddMonths(1) <= desk.Today; m = m.AddMonths(1))
                if (!known.Contains($"earned:{m:yyyy-MM}"))
                    found.Add(Entry($"earned:{m:yyyy-MM}", "Premium earned", m.ToString("MMM yyyy"), "Cover given in the month", m.AddMonths(1).AddDays(-1), "830", "200", LedgerRules.Earned(policies, m, m.AddMonths(1))));

        return found.Where(e => e.Amount != 0 && !known.Contains(e.Source)).OrderBy(e => e.Date).ThenBy(e => e.Source).ToList();
    }

    // ---------- actions ----------

    /// <summary>One change to the accounts at a time.</summary>
    async Task Alone(Func<Task> action)
    {
        await using var tx = await Db.Database.BeginTransactionAsync();
        await Db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7301)");
        await action();
        await Db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    async Task<DateOnly?> ClosedUntil() => await Db.LedgerClosings.MaxAsync(c => (DateOnly?)c.Until);
    async Task<LedgerBatch> Batch(int id) => LedgerRules.Sees(Me.Position) ? await Db.LedgerBatches.Include(b => b.Entries).Include(b => b.PreparedBy).Include(b => b.SentBy).AsSplitQuery().FirstOrDefaultAsync(b => b.Id == id) ?? throw Refuse.Missing() : throw Refuse.Missing();

    public async Task<int> Prepare(PrepareBatch r)
    {
        if (!LedgerRules.Prepares(Me.Position)) throw Refuse.Forbidden("A Finance Officer or Finance Manager prepares journals.");
        if (r.UpTo > desk.Today) throw Refuse.Invalid("Choose today or an earlier day.");
        LedgerBatch batch = null!;
        await Alone(async () =>
        {
            var entries = (await Waiting()).Where(e => e.Date <= r.UpTo).ToList();
            if (entries.Count == 0) throw Refuse.Conflict("Nothing is waiting to be sent up to that day.");
            batch = new() { Number = await Db.NextReference("JNL", "batch_number", desk.Today.Year), Status = BatchStatus.Checking, UpTo = r.UpTo, Count = entries.Count, Total = entries.Sum(e => e.Amount), PreparedById = Me.Id, PreparedAt = desk.Now, Entries = entries };
            Db.LedgerBatches.Add(batch);
            desk.Log(null, "Journals prepared", $"{batch.Number}, {batch.Count} journals up to {r.UpTo:d MMM yyyy}.", AuditScope.System);
        });
        return batch.Id;
    }

    static RuleException? SendBlock(LedgerBatch b, Employee e) =>
        !LedgerRules.Approves(e.Position) ? Refuse.Forbidden("A Finance Manager or the Head of Finance checks and sends journals.")
        : b.Status != BatchStatus.Checking ? Refuse.Conflict("This batch is not waiting to be sent.")
        : b.PreparedById == e.Id ? Refuse.Forbidden("You prepared this batch, so someone else must send it.") : null;

    static RuleException? CancelBlock(LedgerBatch b, Employee e) =>
        !AuthorityRules.IsFinance(e.Position) ? Refuse.Forbidden("Only Finance can cancel a batch.")
        : b.Status is not (BatchStatus.Checking or BatchStatus.Rejected) ? Refuse.Conflict("Only a batch that was not posted can be cancelled.") : null;

    static RuleException? MoveBlock(LedgerBatch b, Employee e) =>
        !LedgerRules.Prepares(e.Position) ? Refuse.Forbidden("A Finance Officer or Finance Manager corrects journals.")
        : b.Status != BatchStatus.Rejected ? Refuse.Conflict("Only a refused batch needs new dates.") : null;

    static void Check(RuleException? no) { if (no != null) throw no; }

    public Task Send(int id) => Alone(async () =>
    {
        var b = await Batch(id);
        Check(SendBlock(b, Me));
        var (accepted, reply) = SimulatedAccounts.Post(b, await ClosedUntil());
        (b.Status, b.Reply, b.SentById, b.SentAt) = (accepted ? BatchStatus.Accepted : BatchStatus.Rejected, reply, Me.Id, desk.Now);
        desk.Log(null, accepted ? "Journals posted" : "Journals refused", $"{b.Number}. {reply} Simulated.", AuditScope.System);
    });

    /// <summary>Journals from a closed month go into the first open day. Their own date stays visible, and someone checks the batch again.</summary>
    public Task MoveDates(int id) => Alone(async () =>
    {
        var b = await Batch(id);
        Check(MoveBlock(b, Me));
        var closed = await ClosedUntil();
        foreach (var e in b.Entries.Where(e => e.PostOn <= closed)) e.PostOn = closed!.Value.AddDays(1);
        (b.Status, b.PreparedById, b.PreparedAt) = (BatchStatus.Checking, Me.Id, desk.Now);
        desk.Log(null, "Journal dates moved", $"{b.Number}, into the first open month.", AuditScope.System);
    });

    /// <summary>The journals go back to waiting, because they are worked out again from their source.</summary>
    public Task Cancel(int id, Reason r) => Alone(async () =>
    {
        var b = await Batch(id);
        Check(CancelBlock(b, Me));
        var refused = b.SentAt != null ? $" The last attempt was refused: {b.Reply}" : "";
        (b.Status, b.Reply) = (BatchStatus.Cancelled, ClaimActions.Text(r.Text, "the reason", 500) + refused);
        Db.LedgerEntries.RemoveRange(b.Entries);
        desk.Log(null, "Journals cancelled", $"{b.Number}. {b.Reply}", AuditScope.System);
    });

    public Task Close(CloseMonth r) => Alone(async () =>
    {
        if (Me.Position != Position.HeadOfFinance) throw Refuse.Forbidden("Only the Head of Finance closes a month.");
        var until = CostRules.MonthOf(r.Month).AddMonths(1).AddDays(-1);
        if (until >= desk.Today) throw Refuse.Invalid("A month can only be closed after it has ended.");
        if (until <= await ClosedUntil()) throw Refuse.Conflict("That month is already closed.");
        if (await Db.LedgerEntries.AnyAsync(e => e.PostOn <= until && e.Batch.Status != BatchStatus.Accepted)) throw Refuse.Conflict("A batch with journals from that month is not posted yet.");
        if ((await Waiting()).Count(e => e.Date <= until) is var left and > 0) throw Refuse.Conflict($"{left} {(left == 1 ? "journal" : "journals")} from that month must be posted first.");
        Db.LedgerClosings.Add(new() { Until = until, ClosedById = Me.Id, ClosedAt = desk.Now });
        desk.Log(null, "Month closed", $"The accounts are closed up to {until:d MMM yyyy}.", AuditScope.System);
    });

    // ---------- pages ----------

    static object Can(RuleException? no) => new { Allowed = no == null, Why = no?.Message };

    public async Task<object> Overview()
    {
        if (!LedgerRules.Sees(Me.Position)) throw Refuse.Forbidden("The accounts are for Finance.");
        var waiting = await Waiting();
        var closed = await ClosedUntil();
        var stored = await Db.LedgerEntries.AsNoTracking().Select(e => new { e.Debit, e.Credit, e.Amount, Posted = e.Batch.Status == BatchStatus.Accepted }).ToListAsync();
        decimal Debits(string code, bool posted) => stored.Where(e => e.Posted == posted && e.Debit == code).Sum(e => e.Amount) - stored.Where(e => e.Posted == posted && e.Credit == code).Sum(e => e.Amount);
        decimal Coming(string code) => waiting.Where(e => e.Debit == code).Sum(e => e.Amount) - waiting.Where(e => e.Credit == code).Sum(e => e.Amount);

        // The other side of the comparison is added up from the records themselves, not from the journals.
        var paid = await Db.Payments.Where(p => p.Status == PaymentStatus.Paid).SumAsync(p => p.Amount);
        // While a total is being revised, the last decided one still counts, in the accounts as well.
        var approved = await Db.Claims.Select(c => c.Proposals.Where(p => p.DecidedAt != null && (p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Superseded)).OrderByDescending(p => p.DecidedAt).ThenByDescending(p => p.Id)
            .Select(p => p.Kind == ProposalKind.Settlement ? p.Amount ?? 0 : 0).FirstOrDefault()).SumAsync(n => n);
        var fees = await Db.Fees.Where(f => f.Status == FeeStatus.Approved).SumAsync(f => f.Amount);
        var records = new (string Code, string From, decimal Amount)[]
        {
            ("090", "Settlements confirmed as paid", -paid), ("810", "Approved settlements that are not paid yet", paid - approved), ("510", "Approved supplier fees", fees),
        };
        var next = closed is { } day ? day.AddDays(1) : waiting.Count > 0 ? CostRules.MonthOf(waiting[0].Date) : (DateOnly?)null;
        return new
        {
            ClosedUntil = closed, CanPrepare = LedgerRules.Prepares(Me.Position), Today = desk.Today,
            CanClose = Me.Position == Position.HeadOfFinance && next is { } n && n.AddMonths(1) <= CostRules.MonthOf(desk.Today) ? next : null,
            Waiting = waiting.GroupBy(e => e.Kind).OrderBy(g => g.Key).Select(g => new { Kind = g.Key, Count = g.Count(), Amount = g.Sum(e => e.Amount), Oldest = g.Min(e => e.Date) }),
            Batches = (await Db.LedgerBatches.AsNoTracking().Include(b => b.PreparedBy).Include(b => b.SentBy).OrderByDescending(b => b.Id).Take(12).ToListAsync()).Select(b => new { b.Id, b.Number, b.Status, b.Count, b.Total, b.UpTo, PreparedBy = b.PreparedBy.Name, b.PreparedAt, SentBy = b.SentBy?.Name }),
            Checks = records.Select(r => new { r.Code, Name = LedgerRules.Name(r.Code), Records = r.From, InApp = Math.Abs(r.Amount), Posted = Math.Abs(Debits(r.Code, true)), Coming = Math.Sign(r.Amount) * (Debits(r.Code, false) + Coming(r.Code)), Difference = r.Amount - Debits(r.Code, true) - Debits(r.Code, false) - Coming(r.Code) }),
            Balances = LedgerRules.Accounts.Select(a => (a, Balance: Debits(a.Code, true))).Select(x => new { x.a.Code, x.a.Name, Debit = Math.Max(0, x.Balance), Credit = Math.Max(0, -x.Balance) }),
        };
    }

    public async Task<object> See(int id)
    {
        var b = await Batch(id);
        var opens = Access.SeesClaims(Me);
        return new
        {
            b.Id, b.Number, b.Status, b.Count, b.Total, b.UpTo, b.Reply, PreparedBy = b.PreparedBy.Name, b.PreparedAt, SentBy = b.SentBy?.Name, b.SentAt,
            CanSend = Can(SendBlock(b, Me)), CanCancel = Can(CancelBlock(b, Me)), CanMove = Can(MoveBlock(b, Me)),
            Accounts = LedgerRules.Accounts.Select(a => new { a.Code, a.Name, Debit = b.Entries.Where(e => e.Debit == a.Code).Sum(e => e.Amount), Credit = b.Entries.Where(e => e.Credit == a.Code).Sum(e => e.Amount) }).Where(a => a.Debit + a.Credit > 0),
            Entries = b.Entries.OrderBy(e => e.Date).ThenBy(e => e.Id).Select(e => new { e.Id, e.Kind, e.Reference, e.Description, e.Date, e.PostOn, e.Debit, e.Credit, e.Amount, ClaimId = opens && e.Kind != "Supplier bills" ? e.ClaimId : null }),
        };
    }
}
