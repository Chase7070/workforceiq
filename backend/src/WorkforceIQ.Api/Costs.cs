using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

public record NewTime(Guid RequestId, DateOnly Date, TimeOnly Start, TimeOnly Finish, int BreakMinutes, string Note, int? ClaimId = null, int? ReplacesId = null, string? CorrectionReason = null);
public record NewFee(Guid RequestId, string Supplier, string Invoice, string Description, decimal Amount, DateOnly IncurredOn);
public record FeeDecision(bool Approve, string Reason);
public record NewBudget(int DepartmentId, DateOnly From, decimal Monthly, string Reason, int? ReplacesId = null);

public static class CostRules
{
    public static bool IsWorkday(DateOnly d) => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    public static DateOnly NextWorkday(DateOnly d)
    {
        do d = d.AddDays(1); while (!IsWorkday(d));
        return d;
    }

    /// <summary>Due days skip weekends, so work handed out on a Friday is not late on Monday morning.</summary>
    public static DateOnly AddWorkdays(DateOnly d, int days) { for (; days > 0; days--) d = NextWorkday(d); return d; }

    public static int Minutes(TimeOnly start, TimeOnly finish) => (int)(finish - start).TotalMinutes;

    /// <summary>POL-007 §2.2: by the end of the next working day.</summary>
    public static bool IsLate(DateOnly worked, DateOnly recorded) => recorded > NextWorkday(worked);

    /// <summary>How far back time can be added, and so how far back it is listed for correction.</summary>
    public const int DaysToAdd = 60;

    public static decimal Cost(int minutes, decimal rate) => Math.Round(minutes * rate / 60m, 2, MidpointRounding.AwayFromZero);

    /// <summary>Invented standard rates for each position, not anyone's pay. The first two come from the example in the requirements.</summary>
    public static decimal HourlyCost(Position p) => p switch
    {
        Position.ClaimsOfficer => 40, Position.ClaimsManager => 65, Position.CustomerServiceOfficer => 35, Position.HeadOfClaims => 95, Position.ExecutiveApprover => 140, Position.FinanceOfficer => 42,
        Position.FinanceManager => 68, Position.HeadOfFinance => 98, Position.Underwriter => 55, Position.HeadOfUnderwriting => 95, _ => 50,
    };

    public static DateOnly MonthOf(DateOnly d) => new(d.Year, d.Month, 1);

    static bool SeesEveryDepartment(Position p) => p is Position.FinanceManager or Position.HeadOfFinance or Position.ExecutiveApprover;
    /// <summary>Finance Managers and the executive see every department. The other heads see their own.</summary>
    public static bool SeesCosts(Position p) => SeesEveryDepartment(p) || p is Position.HeadOfClaims or Position.HeadOfUnderwriting;
    public static bool SeesDepartment(Employee e, int departmentId) => SeesEveryDepartment(e.Position) || SeesCosts(e.Position) && e.DepartmentId == departmentId;
    /// <summary>What staff time on one claim cost. The officer sees supplier fees only.</summary>
    public static bool SeesClaimCost(Position p) => SeesCosts(p) && p != Position.HeadOfUnderwriting;

    /// <summary>Allowed after closing too, because invoices often arrive late.</summary>
    public static RuleException? RecordFeeBlock(Claim c, Employee e) =>
        ClaimRules.Excluded(c, e) ? Refuse.Forbidden("You cannot act on this claim because your independence is in question.")
        : c.OfficerId == e.Id || AuthorityRules.Reaches(e.Position, Position.ClaimsManager) ? null : Refuse.Forbidden("Only the Claims Officer on this claim or a Claims Manager can record a supplier fee.");

    public static RuleException? DecideFeeBlock(Claim c, SupplierFee f, Employee e) =>
        f.Status != FeeStatus.Waiting ? Refuse.Conflict("This fee already has an answer.")
        : !AuthorityRules.Reaches(e.Position, Position.ClaimsManager) ? Refuse.Forbidden("Only a Claims Manager or above can approve a supplier fee.")
        : f.RecordedById == e.Id ? Refuse.Forbidden("You recorded this fee, so someone else must approve it.")
        : ClaimRules.Excluded(c, e) ? Refuse.Forbidden("You cannot act on this claim because your independence is in question.") : null;

    public static RuleException? WithdrawFeeBlock(SupplierFee f, Employee e) =>
        f.Status != FeeStatus.Waiting ? Refuse.Conflict("This fee already has an answer.") : f.RecordedById != e.Id ? Refuse.Forbidden("Only the person who recorded this fee can withdraw it.") : null;

    /// <summary>For a mistake found after approval. The fee stays in the list and stops counting.</summary>
    public static RuleException? ReverseFeeBlock(Claim c, SupplierFee f, Employee e) =>
        f.Status != FeeStatus.Approved ? Refuse.Conflict("Only an approved fee can be reversed.")
        : !AuthorityRules.Reaches(e.Position, Position.ClaimsManager) ? Refuse.Forbidden("Only a Claims Manager or above can reverse a supplier fee.")
        : ClaimRules.Excluded(c, e) ? Refuse.Forbidden("You cannot act on this claim because your independence is in question.") : null;
}

/// <summary>Hours worked, supplier fees and department budgets. Handling a claim costs money apart from what the customer is paid, so the two are never added up as one cost.</summary>
public class Costs(Desk desk)
{
    Db Db => desk.Db;
    Employee Me => desk.Me;
    static void Check(RuleException? refusal) { if (refusal != null) throw refusal; }

    // ---------- hours worked ----------

    /// <summary>POL-007 §2.2. Every hour worked is kept, whether or not anyone approved it.</summary>
    public async Task RecordTime(NewTime r)
    {
        if (r.RequestId == Guid.Empty) throw Refuse.Invalid("The request has no identifier. Reload the page and try again.");
        await using var tx = await Db.Database.BeginTransactionAsync();
        await Db.Database.ExecuteSqlAsync($"select 1 from \"Employees\" where \"Id\" = {Me.Id} for no key update");
        if (await Db.TimeEntries.AnyAsync(e => e.RequestId == r.RequestId)) return;

        if (r.Finish <= r.Start) throw Refuse.Invalid("The finish must be later than the start. For work past midnight, add one entry for each day.");
        var minutes = CostRules.Minutes(r.Start, r.Finish) - r.BreakMinutes;
        if (r.BreakMinutes < 0 || minutes <= 0) throw Refuse.Invalid("The break must be shorter than the time worked.");
        if (r.Date > desk.Today || r.Date == desk.Today && r.Finish > desk.TimeNow) throw Refuse.Invalid("Record time after you have worked it.");
        if (r.Date < desk.Today.AddDays(-CostRules.DaysToAdd)) throw Refuse.Invalid($"Time older than {CostRules.DaysToAdd} days cannot be added here.");

        TimeEntry? old = null;
        if (r.ReplacesId != null)
        {
            old = await Db.TimeEntries.FirstOrDefaultAsync(e => e.Id == r.ReplacesId && e.EmployeeId == Me.Id) ?? throw Refuse.Missing();
            if (old.ReplacedAt != null) throw Refuse.Conflict("This entry was already corrected. Correct the newer one.");
        }
        if (await Db.TimeEntries.AnyAsync(e => e.EmployeeId == Me.Id && e.ReplacedAt == null && e.Id != r.ReplacesId && e.Date == r.Date && e.Start < r.Finish && r.Start < e.Finish))
            throw Refuse.Conflict("You already recorded time that overlaps this.");
        if (r.ClaimId != null)
        {
            var received = await WorkedOn().Where(c => c.Id == r.ClaimId).Select(c => (DateOnly?)c.ReceivedOn).FirstOrDefaultAsync() ?? throw Refuse.Invalid("Choose a claim you have worked on.");
            if (r.Date < received) throw Refuse.Invalid("This claim was not registered yet on that day.");
        }

        if (old != null) old.ReplacedAt = desk.Now;
        Db.TimeEntries.Add(new()
        {
            RequestId = r.RequestId, EmployeeId = Me.Id, DepartmentId = old?.DepartmentId ?? Me.DepartmentId, ClaimId = r.ClaimId, Date = r.Date, Start = r.Start, Finish = r.Finish, BreakMinutes = r.BreakMinutes, Minutes = minutes,
            Note = ClaimActions.Text(r.Note, "what you worked on", 500), HourlyCost = old?.HourlyCost ?? CostRules.HourlyCost(Me.Position), RecordedAt = desk.Now, RecordedLate = CostRules.IsLate(r.Date, desk.Today),
            ReplacesId = old?.Id, CorrectionReason = old == null ? "" : ClaimActions.Text(r.CorrectionReason, "why it changes", 500),
        });
        await Db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>Claims where I have had a task or taken a step.</summary>
    IQueryable<Claim> WorkedOn() => Db.Claims.Where(c => c.Tasks.Any(t => t.AssigneeId == Me.Id) || Db.Audit.Any(a => a.ClaimId == c.Id && a.ActorId == Me.Id));

    public async Task<object> Hours()
    {
        var since = desk.Today.AddDays(-CostRules.DaysToAdd);
        var entries = await Db.TimeEntries.AsNoTracking().Where(e => e.EmployeeId == Me.Id && e.Date >= since).OrderByDescending(e => e.Date).ThenByDescending(e => e.Start).ThenByDescending(e => e.Id)
            .Select(e => new { e.Id, e.Date, e.Start, e.Finish, e.BreakMinutes, e.Minutes, e.ClaimId, Claim = e.Claim!.Reference, e.Note, e.RecordedLate, e.CorrectionReason, Replaced = e.ReplacedAt != null }).ToListAsync();
        return new
        {
            desk.Today, Entries = entries,
            Claims = await WorkedOn().AsNoTracking().OrderByDescending(c => c.Id).Take(50).Select(c => new { c.Id, c.Reference, Address = c.Policy.InsuredItem }).ToListAsync(),
        };
    }

    // ---------- supplier fees ----------

    public Task AddFee(int claimId, NewFee r) => desk.Change(claimId, async c =>
    {
        if (r.RequestId == Guid.Empty) throw Refuse.Invalid("The request has no identifier. Reload the page and try again.");
        if (await Db.Fees.AnyAsync(f => f.RequestId == r.RequestId)) return [];
        Check(CostRules.RecordFeeBlock(c, Me));
        AuthorityRules.CheckAmount(r.Amount);
        if (r.IncurredOn > desk.Today || r.IncurredOn < c.ReceivedOn) throw Refuse.Invalid("Choose a day between the first report and today.");
        var fee = new SupplierFee
        {
            RequestId = r.RequestId, ClaimId = c.Id, Supplier = ClaimActions.Text(r.Supplier, "the supplier", 120), Invoice = ClaimActions.Text(r.Invoice, "the invoice number", 60), Description = ClaimActions.Text(r.Description, "what the fee is for", 300),
            Amount = r.Amount, IncurredOn = r.IncurredOn, Status = FeeStatus.Waiting, RecordedById = Me.Id, RecordedAt = desk.Now,
        };
        // One invoice is only counted once, whichever claim it was entered on.
        await Db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtext('supplier-invoice'))");
        var (supplier, invoice) = (fee.Supplier.ToLowerInvariant(), fee.Invoice.ToLowerInvariant());
        if (await Db.Fees.AnyAsync(f => f.Supplier.ToLower() == supplier && f.Invoice.ToLower() == invoice && (f.Status == FeeStatus.Waiting || f.Status == FeeStatus.Approved)))
            throw Refuse.Conflict("This invoice from this supplier is already recorded.");
        Db.Fees.Add(fee);
        desk.Log(c.Id, "Supplier fee recorded", $"{fee.Supplier}, {Words.Money(fee.Amount)}. It is not part of the settlement.", AuditScope.Claims);
        return [];
    });

    Task ChangeFee(int claimId, int feeId, Func<Claim, SupplierFee, string> action) => desk.Change(claimId, async c =>
    {
        var f = await Db.Fees.FirstOrDefaultAsync(f => f.Id == feeId && f.ClaimId == claimId) ?? throw Refuse.Missing();
        var done = action(c, f);
        desk.Log(c.Id, done, $"{f.Supplier}, {Words.Money(f.Amount)}.", AuditScope.Claims);
        return [];
    });

    public Task DecideFee(int claimId, int feeId, FeeDecision r) => ChangeFee(claimId, feeId, (c, f) =>
    {
        Check(CostRules.DecideFeeBlock(c, f, Me));
        f.Note = ClaimActions.Text(r.Reason, "the reason", 500);
        f.Status = r.Approve ? FeeStatus.Approved : FeeStatus.Declined;
        (f.DecidedById, f.DecidedAt) = (Me.Id, desk.Now);
        return r.Approve ? "Supplier fee approved" : "Supplier fee declined";
    });

    public Task WithdrawFee(int claimId, int feeId, Reason r) => ChangeFee(claimId, feeId, (c, f) =>
    {
        Check(CostRules.WithdrawFeeBlock(f, Me));
        (f.Note, f.Status) = (ClaimActions.Text(r.Text, "the reason", 500), FeeStatus.Withdrawn);
        return "Supplier fee withdrawn";
    });

    public Task ReverseFee(int claimId, int feeId, Reason r) => ChangeFee(claimId, feeId, (c, f) =>
    {
        Check(CostRules.ReverseFeeBlock(c, f, Me));
        (f.Note, f.Status) = (ClaimActions.Text(r.Text, "the reason", 500), FeeStatus.Reversed);
        (f.DecidedById, f.DecidedAt) = (Me.Id, desk.Now);
        return "Supplier fee reversed";
    });

    /// <summary>Fees this person can approve now.</summary>
    public async Task<object> FeesToDecide()
    {
        if (!AuthorityRules.Reaches(Me.Position, Position.ClaimsManager)) return Array.Empty<object>();
        var waiting = await Db.Fees.AsNoTracking().Include(f => f.RecordedBy).Include(f => f.Claim).ThenInclude(c => c.Exclusions).Include(f => f.Claim).ThenInclude(c => c.Policy)
            .Include(f => f.Claim).ThenInclude(c => c.Holds).Where(f => f.Status == FeeStatus.Waiting).OrderBy(f => f.Id).ToListAsync();
        return waiting.Where(f => CostRules.DecideFeeBlock(f.Claim, f, Me) == null)
            .Select(f => new { f.Id, f.ClaimId, Claim = f.Claim.Reference, Address = f.Claim.Policy.InsuredItem, f.Supplier, f.Description, f.Amount, RecordedBy = f.RecordedBy.Name });
    }

    /// <summary>The cost section of a claim. Fees for Claims, totals for the people who manage costs.</summary>
    public async Task<object?> ForClaim(Claim c)
    {
        var totals = CostRules.SeesClaimCost(Me.Position);
        if (!totals && !AuthorityRules.IsClaims(Me.Position)) return null;
        var fees = await Db.Fees.AsNoTracking().Include(f => f.RecordedBy).Include(f => f.DecidedBy).Where(f => f.ClaimId == c.Id).OrderByDescending(f => f.Id).ToListAsync();
        static object Can(RuleException? no) => new { Allowed = no == null, Why = no?.Message };
        var approved = fees.Where(f => f.Status == FeeStatus.Approved).Sum(f => f.Amount);
        var staff = totals ? await Staff(Db.TimeEntries.Where(e => e.ClaimId == c.Id)) : 0;
        return new
        {
            Fees = fees.Select(f => new { f.Id, f.Supplier, f.Invoice, f.Description, f.Amount, f.IncurredOn, f.Status, RecordedBy = f.RecordedBy.Name, DecidedBy = f.DecidedBy?.Name, f.Note,
                CanDecide = Can(CostRules.DecideFeeBlock(c, f, Me)), CanWithdraw = Can(CostRules.WithdrawFeeBlock(f, Me)), CanReverse = Can(CostRules.ReverseFeeBlock(c, f, Me)) }),
            Approved = approved, Waiting = fees.Where(f => f.Status == FeeStatus.Waiting).Sum(f => f.Amount), CanRecord = Can(CostRules.RecordFeeBlock(c, Me)),
            Handling = totals ? new { Staff = staff, Fees = approved, Total = staff + approved, Paid = c.Payments.Where(p => p.Status == PaymentStatus.Paid).Sum(p => p.Amount) } : null,
        };
    }

    public static async Task<decimal> Staff(IQueryable<TimeEntry> entries) =>
        (await entries.Where(e => e.ReplacedAt == null).Select(e => new { e.Minutes, e.HourlyCost }).ToListAsync()).Sum(e => CostRules.Cost(e.Minutes, e.HourlyCost));

    // ---------- budgets and the monthly picture ----------

    public async Task SetBudget(NewBudget r)
    {
        if (Me.Position != Position.HeadOfFinance) throw Refuse.Forbidden("Only the Head of Finance can set a budget.");
        await using var tx = await Db.Database.BeginTransactionAsync();
        await Db.Database.ExecuteSqlAsync($"select 1 from \"Departments\" where \"Id\" = {r.DepartmentId} for no key update");
        var department = await Db.Departments.FirstOrDefaultAsync(d => d.Id == r.DepartmentId) ?? throw Refuse.Missing();
        var month = CostRules.MonthOf(desk.Today);
        if (r.From != CostRules.MonthOf(r.From) || r.From < month || r.From > month.AddMonths(12)) throw Refuse.Invalid("Choose a month from this one up to a year ahead. Earlier months keep the budget they had.");
        if (r.Monthly is < 0 or > 10_000_000 || decimal.Round(r.Monthly, 2) != r.Monthly) throw Refuse.Invalid("Enter a monthly amount from 0 to 10,000,000, with at most two decimal places.");
        var now = Effective(await Db.Budgets.Where(b => b.DepartmentId == r.DepartmentId).ToListAsync(), r.From);
        if (now?.Id != r.ReplacesId) throw Refuse.Conflict("Someone changed this budget while you had the page open. Look at the new one first.");
        Db.Budgets.Add(new() { DepartmentId = r.DepartmentId, From = r.From, Monthly = r.Monthly, Reason = ClaimActions.Text(r.Reason, "the reason", 500), SetById = Me.Id, SetAt = desk.Now });
        desk.Log(null, "Budget set", $"{department.Name}, {Words.Money(r.Monthly)} a month from {r.From:MMM yyyy}.", AuditScope.System);
        await Db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    static Budget? Effective(IEnumerable<Budget> budgets, DateOnly month) => budgets.Where(b => b.From <= month).OrderBy(b => b.From).ThenBy(b => b.Id).LastOrDefault();

    public async Task<object> Month(DateOnly? asked)
    {
        if (!CostRules.SeesCosts(Me.Position)) throw Refuse.Forbidden("Costs are for heads of department and Finance Managers.");
        var current = CostRules.MonthOf(desk.Today);
        var month = CostRules.MonthOf(asked ?? current);
        var earliest = current.AddYears(-3);
        if (month > current || month < earliest) throw Refuse.Invalid("Choose this month or an earlier one.");
        var first = month.AddMonths(-5);
        var end = month.AddMonths(1);

        var departments = (await Db.Departments.AsNoTracking().OrderBy(d => d.Id).ToListAsync()).Where(d => CostRules.SeesDepartment(Me, d.Id)).ToList();
        var budgets = await Db.Budgets.AsNoTracking().Include(b => b.SetBy).ToListAsync();
        var time = await Db.TimeEntries.AsNoTracking().Where(e => e.ReplacedAt == null && e.Date >= first && e.Date < end).Select(e => new { e.DepartmentId, e.Date, e.Minutes, e.HourlyCost }).ToListAsync();
        var fees = await Db.Fees.AsNoTracking().Where(f => (f.Status == FeeStatus.Approved || f.Status == FeeStatus.Waiting) && f.IncurredOn >= first && f.IncurredOn < end).Select(f => new { f.IncurredOn, f.Amount, f.Status }).ToListAsync();
        // Suppliers work on claims, so their fees belong to the Claims department.
        var claimsDepartment = await Db.Employees.Where(e => e.Position == Position.HeadOfClaims).Select(e => e.DepartmentId).FirstAsync();

        decimal StaffIn(DateOnly m, int d) => time.Where(e => e.DepartmentId == d && CostRules.MonthOf(e.Date) == m).Sum(e => CostRules.Cost(e.Minutes, e.HourlyCost));
        decimal FeesIn(DateOnly m, int d, FeeStatus s) => d != claimsDepartment ? 0 : fees.Where(f => f.Status == s && CostRules.MonthOf(f.IncurredOn) == m).Sum(f => f.Amount);

        var rows = departments.Select(d =>
        {
            var budget = Effective(budgets.Where(b => b.DepartmentId == d.Id), month);
            var (staff, approved) = (StaffIn(month, d.Id), FeesIn(month, d.Id, FeeStatus.Approved));
            return new { d.Id, d.Name, BudgetId = budget?.Id, Budget = budget?.Monthly, Staff = staff, Fees = approved, Total = staff + approved, Left = budget?.Monthly - staff - approved, Waiting = FeesIn(month, d.Id, FeeStatus.Waiting) };
        }).ToList();

        return new
        {
            Month = month, Current = current, Earliest = earliest, Departments = rows, CanSetBudget = Me.Position == Position.HeadOfFinance && month == current,
            // What applies in each month that can still be set, so a change says which budget it replaces.
            Ahead = Me.Position != Position.HeadOfFinance ? null : Enumerable.Range(0, 13).Select(n => current.AddMonths(n)).Select(m => new
            {
                Month = m, Budgets = departments.Select(d => (d.Id, Now: Effective(budgets.Where(b => b.DepartmentId == d.Id), m))).Where(d => d.Now != null).Select(d => new { DepartmentId = d.Id, d.Now!.Id }),
            }),
            Months = Enumerable.Range(0, 6).Select(n => first.AddMonths(n)).Select(m =>
            {
                var set = departments.Select(d => Effective(budgets.Where(b => b.DepartmentId == d.Id), m)).Where(b => b != null).ToList();
                return new { Month = m, Staff = departments.Sum(d => StaffIn(m, d.Id)), Fees = departments.Sum(d => FeesIn(m, d.Id, FeeStatus.Approved)), Budget = set.Count == 0 ? (decimal?)null : set.Sum(b => b!.Monthly) };
            }),
            Budgets = budgets.Where(b => departments.Any(d => d.Id == b.DepartmentId)).OrderByDescending(b => b.Id).Take(20).Select(b => new { b.Id, Department = departments.First(d => d.Id == b.DepartmentId).Name, b.From, b.Monthly, b.Reason, SetBy = b.SetBy.Name, b.SetAt }),
            Claims = CostRules.SeesClaimCost(Me.Position) ? await DearestClaims(month, end) : null,
        };
    }

    /// <summary>The ten claims that cost most to handle this month. Settlements are in their own column.</summary>
    async Task<object> DearestClaims(DateOnly from, DateOnly to)
    {
        var time = (await Db.TimeEntries.AsNoTracking().Where(e => e.ReplacedAt == null && e.ClaimId != null && e.Date >= from && e.Date < to).Select(e => new { Id = e.ClaimId!.Value, e.Minutes, e.HourlyCost }).ToListAsync()).Select(e => new { e.Id, Cost = CostRules.Cost(e.Minutes, e.HourlyCost), Fee = 0m });
        var fees = (await Db.Fees.AsNoTracking().Where(f => f.Status == FeeStatus.Approved && f.IncurredOn >= from && f.IncurredOn < to).Select(f => new { f.ClaimId, f.Amount }).ToListAsync()).Select(f => new { Id = f.ClaimId, Cost = 0m, Fee = f.Amount });
        var costs = time.Concat(fees).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => (Staff: g.Sum(x => x.Cost), Fees: g.Sum(x => x.Fee)));
        // Finance only opens claims that Claims has approved, so the others stay in the totals without a name.
        var claims = (await Db.Claims.AsNoTracking().Include(c => c.Proposals).Include(c => c.Payments).Include(c => c.Policy).AsSplitQuery().Where(c => costs.Keys.Contains(c.Id)).ToListAsync()).ToDictionary(c => c.Id);
        var open = costs.Where(x => Access.CanOpen(Me, claims[x.Key])).OrderByDescending(x => x.Value.Staff + x.Value.Fees).ThenBy(x => x.Key).ToList();
        var hidden = costs.Where(x => !Access.CanOpen(Me, claims[x.Key])).ToList();
        return new
        {
            Rows = open.Take(10).Select(x => new { Id = x.Key, claims[x.Key].Reference, Address = claims[x.Key].Policy.InsuredItem, x.Value.Staff, x.Value.Fees, Total = x.Value.Staff + x.Value.Fees, Paid = claims[x.Key].Payments.Where(p => p.Status == PaymentStatus.Paid).Sum(p => p.Amount) }),
            Hidden = hidden.Count, HiddenTotal = hidden.Sum(x => x.Value.Staff + x.Value.Fees),
        };
    }
}
