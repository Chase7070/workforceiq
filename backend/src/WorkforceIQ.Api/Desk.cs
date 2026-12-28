using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

/// <summary>The signed-in employee, loaded fresh for every request.</summary>
public class CurrentUser
{
    Employee? employee;
    public Employee Employee { get => employee ?? throw Refuse.Forbidden("Sign in first."); set => employee = value; }
    public bool Known => employee != null;
}

/// <summary>
/// Everything one change to a claim needs. Each change locks the claim row, checks the rules, writes the history
/// and brings the task list in line, all in one transaction. Two people acting at once are handled one after the other.
/// </summary>
public class Desk(Db db, TimeProvider clock, CurrentUser me)
{
    static readonly TimeZoneInfo Auckland = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Auckland");

    public Db Db => db;
    public Employee Me => me.Employee;
    public DateTimeOffset Now => clock.GetUtcNow();
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, Auckland).DateTime);

    public TimeOnly TimeNow => TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, Auckland).DateTime);

    /// <summary>Employed people with an enabled account, with their delegations.</summary>
    public List<Employee> Staff { get; private set; } = [];

    public async Task LoadStaff() => Staff = await db.Employees.Include(e => e.Delegations).Include(e => e.Skills).Include(e => e.Absences.Where(a => a.CancelledAt == null)).AsSplitQuery()
        .Where(e => e.Employed && db.Users.Any(a => a.EmployeeId == e.Id && a.Enabled)).OrderBy(e => e.Id).ToListAsync();

    public Task<Claim?> Load(int id) => db.Claims
        .Include(c => c.Policy).ThenInclude(p => p.Customer).Include(c => c.Policy).ThenInclude(p => p.Versions).Include(c => c.Officer).Include(c => c.Evidence)
        .Include(c => c.Holds).ThenInclude(h => h.Reviewer).Include(c => c.Holds).ThenInclude(h => h.ConflictedEmployee)
        .Include(c => c.Proposals).ThenInclude(p => p.PreparedBy).Include(c => c.Proposals).ThenInclude(p => p.DecidedBy)
        .Include(c => c.Payments).ThenInclude(p => p.PreparedBy).Include(c => c.Payments).ThenInclude(p => p.ReleasedBy)
        .Include(c => c.Exclusions).Include(c => c.Reviews).ThenInclude(r => r.Reviewer)
        .Include(c => c.Tasks).ThenInclude(t => t.Assignee)
        .AsSplitQuery().FirstOrDefaultAsync(c => c.Id == id);

    /// <remarks>Rows are locked with "for no key update". A plain "for update" would also block other rows that only point here, and two people could then wait for each other.</remarks>
    public async Task Change(int claimId, Func<Claim, Task<TaskKind[]>> action)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"select 1 from \"Claims\" where \"Id\" = {claimId} for no key update");
        await LoadStaff();
        var claim = await Load(claimId);
        if (claim == null || !Access.CanOpen(Me, claim)) throw Refuse.Missing();
        var finished = await action(claim);
        await db.SaveChangesAsync();
        await SyncTasks(claim, finished);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public Task Change(int claimId, Func<Claim, TaskKind[]> action) => Change(claimId, c => Task.FromResult(action(c)));

    /// <summary>Hands work on or back after someone's access changed.</summary>
    public async Task Resync(int claimId)
    {
        await db.Database.ExecuteSqlAsync($"select 1 from \"Claims\" where \"Id\" = {claimId} for no key update");
        await SyncTasks((await Load(claimId))!, []);
        await db.SaveChangesAsync();
    }

    public void Log(int? claimId, string action, string detail, AuditScope scope, string privateDetail = "", PrivateTo to = PrivateTo.Nobody) =>
        db.Audit.Add(new AuditEvent { At = Now, ActorId = Me.Id, ClaimId = claimId, Action = action, Detail = detail, Scope = scope, PrivateDetail = privateDetail, PrivateTo = to });

    // ---------- tasks ----------

    record Wanted(TaskKind Kind, int Subject, string Title, string DoneWhen, int DueInDays, List<Employee> Eligible, DateOnly? DueOn = null);

    /// <summary>
    /// The open tasks always follow from the state of the claim. That is why nothing is handed out twice, and why finishing
    /// a task can never approve a claim. Tasks named in finished are done, others no longer needed are cancelled.
    /// </summary>
    public async Task SyncTasks(Claim claim, TaskKind[] finished)
    {
        await HandOverWhileAway(claim);
        var wanted = WantedTasks(claim).ToList();
        foreach (var task in claim.Tasks.Where(t => t.Status == WorkTaskStatus.Open).ToList())
        {
            var match = wanted.FirstOrDefault(w => w.Kind == task.Kind && w.Subject == task.SubjectId);
            if (match == null)
            {
                task.Status = finished.Contains(task.Kind) ? WorkTaskStatus.Done : WorkTaskStatus.Cancelled;
                task.FinishedAt = Now;
                continue;
            }
            wanted.Remove(match);
            task.Title = match.Title;
            if (match.DueOn != null && !task.DueAgreed) task.DueAt = EndOf(match.DueOn.Value);
            var due = DayOf(task.DueAt);
            if (task.Chosen && AtWork(EligibleFor(claim, task), due, onlyThem: true).Any(e => e.Id == task.AssigneeId)) continue;
            if (Preferred(AtWork(match.Eligible, due)).Any(e => e.Id == task.AssigneeId)) continue;
            var before = task.Assignee;
            Assign(task, await Choose(match.Eligible, claim, due, before));
            task.Chosen = false;
            if (before != null && task.Assignee != null && IsAway(before, due)) LogMoved(claim, task.Title, before, task.Assignee, ClaimActions.CanBeSeenByFinance(task));
        }
        foreach (var w in wanted)
        {
            var due = w.DueOn ?? CostRules.AddWorkdays(Today, w.DueInDays);
            var task = new WorkTask
            {
                Claim = claim, ClaimId = claim.Id, Kind = w.Kind, SubjectId = w.Subject, Title = w.Title, DoneWhen = w.DoneWhen,
                CreatedAt = Now, DueAt = EndOf(due), Status = WorkTaskStatus.Open, RemainingHours = WorkRules.Estimate(w.Kind),
            };
            Assign(task, await Choose(w.Eligible, claim, due));
            claim.Tasks.Add(task);
        }
    }

    void LogMoved(Claim c, string title, Employee from, Employee to, bool finance) =>
        Log(c.Id, "Task moved", $"{title} is now with {to.Name}, because {from.Name} is away when it is due.", finance ? AuditScope.ClaimsAndFinance : AuditScope.Claims);

    // ---------- who is at work, and who suits the work ----------

    /// <summary>Away on the day the work is due. Late work counts as due today.</summary>
    public bool IsAway(Employee e, DateOnly due) => e.AwayOn(due < Today ? Today : due);

    /// <summary>If everyone who may do the work is away, it stays with them, and the team page shows it.</summary>
    List<Employee> AtWork(List<Employee> people, DateOnly due, bool onlyThem = false)
    {
        var here = people.Where(e => !IsAway(e, due)).ToList();
        return here.Count > 0 || onlyThem ? here : people;
    }

    /// <summary>
    /// The first suggestion: at work when it is due, the lowest level that may do it, usually handles this kind of insurance,
    /// covers for the person who is away, and has the most free hours. A manager can always choose someone else.
    /// </summary>
    public async Task<Employee?> Choose(List<Employee> people, Claim claim, DateOnly due, Employee? instead = null) =>
        (await Rank(Preferred(AtWork(people, due)), claim, due, instead)).FirstOrDefault().Person;

    async Task<List<(Employee Person, decimal Free)>> Rank(List<Employee> people, Claim claim, DateOnly due, Employee? instead)
    {
        if (people.Count < 2) return people.Select(p => (p, 0m)).ToList();
        var free = await FreeHours(people.Select(p => p.Id).ToList(), due);
        var cover = CoverFor(instead, due);
        return people.OrderBy(p => p.Position).ThenByDescending(p => Suits(p, claim)).ThenByDescending(p => p.Id == cover)
            .ThenByDescending(p => free[p.Id].Free).ThenBy(p => free[p.Id].Open).ThenBy(p => p.Id).Select(p => (p, free[p.Id].Free)).ToList();
    }

    int? CoverFor(Employee? away, DateOnly due) => away?.Absences.FirstOrDefault(a => a.Includes(due < Today ? Today : due))?.CoverId;

    /// <summary>Only Claims people have skills. For everyone else this changes nothing.</summary>
    static bool Suits(Employee e, Claim c) => e.Skills.Any(s => s.Product == c.Policy.Product);

    public record Suggestion(int Id, string Name, string Position, string Why);
    public record Suggestions(IReadOnlyList<Suggestion> People, IReadOnlyList<string> Away);

    /// <summary>Everyone who may take this task, the best fit first, each with the reasons in words.</summary>
    public async Task<Suggestions> Suggest(Claim c, WorkTask task)
    {
        var due = DayOf(task.DueAt) is var d && d < Today ? Today : DayOf(task.DueAt);
        var others = EligibleFor(c, task).Where(e => e.Id != task.AssigneeId).ToList();
        var here = others.Where(e => !IsAway(e, due)).ToList();
        var free = await FreeHours(here.Select(e => e.Id).ToList(), due);
        var cover = CoverFor(task.Assignee, due);
        var claims = !ClaimActions.CanBeSeenByFinance(task);
        string Why(Employee e)
        {
            var parts = new List<string>();
            if (e.Id == cover) parts.Add($"Covers for {task.Assignee!.Name}.");
            if (claims) parts.Add(Suits(e, c) ? $"Handles {CoverRules.Word(c.Policy.Product)} claims." : $"Does not usually handle {CoverRules.Word(c.Policy.Product)} claims.");
            if (task.Kind == TaskKind.DecideClaim && c.CurrentProposal is { } p && AuthorityRules.Current(e.Delegations, DelegationKind.ClaimsDecision, p.Amount ?? 0, Today) is { } limit)
                parts.Add(limit.Limit is { } most ? $"May decide up to {Words.Money(most)}." : "Has no preset limit.");
            if (task.Kind == TaskKind.ReleasePayment && c.CurrentApproval is { } approved && AuthorityRules.Current(e.Delegations, DelegationKind.PaymentRelease, approved.Amount ?? 0, Today) is { } release)
                parts.Add(release.Limit is { } top ? $"May release payments on approvals up to {Words.Money(top)}." : "Has no preset limit.");
            var hours = free[e.Id].Free;
            parts.Add(hours > 0 ? $"{hours:0.##} hours free by {due:d MMM}." : hours == 0 ? $"No free hours by {due:d MMM}." : $"Already has {-hours:0.##} hours too much by {due:d MMM}.");
            return string.Join(" ", parts);
        }
        return new((await Rank(here, c, due, task.Assignee)).Select(x => new Suggestion(x.Person.Id, x.Person.Name, Words.For(x.Person.Position), Why(x.Person))).ToList(),
            others.Except(here).Select(e => e.Name).ToList());
    }

    /// <summary>Hours free by the end of a day, after the work already due by then. Below zero means it does not fit.</summary>
    async Task<Dictionary<int, (decimal Free, decimal Open)>> FreeHours(List<int> ids, DateOnly due)
    {
        if (ids.Count == 0) return [];
        var open = await db.Tasks.Where(t => t.Status == WorkTaskStatus.Open && t.AssigneeId != null && ids.Contains(t.AssigneeId.Value)).GroupBy(t => t.AssigneeId!.Value).ToDictionaryAsync(g => g.Key, g => g.Sum(t => t.RemainingHours));
        return (await Loads(ids, Math.Clamp(due.DayNumber - Today.DayNumber + 1, 1, 60))).ToDictionary(x => x.Key, x =>
        {
            var until = x.Value.Where(d => d.Date <= due).DefaultIfEmpty(x.Value[0]).ToList();
            return (until.Sum(d => d.Available) - until.Sum(d => d.Due), open.GetValueOrDefault(x.Key));
        });
    }

    /// <summary>The coming working days of each person: free hours after meetings and days away, and the work due.</summary>
    public async Task<Dictionary<int, List<DayLoad>>> Loads(List<int> ids, int days)
    {
        var today = Today;
        var busy = await db.Commitments.AsNoTracking().Where(c => ids.Contains(c.EmployeeId) && c.CancelledAt == null && c.Date >= today).ToListAsync();
        var away = await db.Absences.AsNoTracking().Where(a => ids.Contains(a.EmployeeId) && a.CancelledAt == null && a.Until >= today).ToListAsync();
        var tasks = await db.Tasks.AsNoTracking().Where(t => t.Status == WorkTaskStatus.Open && t.AssigneeId != null && ids.Contains(t.AssigneeId.Value))
            .Select(t => new { Id = t.AssigneeId!.Value, t.DueAt, t.RemainingHours }).ToListAsync();
        var worked = await db.TimeEntries.Where(e => ids.Contains(e.EmployeeId) && e.ReplacedAt == null && e.Date == today)
            .GroupBy(e => e.EmployeeId).ToDictionaryAsync(g => g.Key, g => g.Sum(e => e.Minutes));
        return ids.ToDictionary(id => id, id => WorkRules.Plan(today, days,
            date => away.Any(a => a.EmployeeId == id && a.Includes(date)) ? [WorkRules.AllDay] : busy.Where(b => b.EmployeeId == id && b.Date == date).Select(b => new Slot(b.Start, b.Finish)).ToList(),
            tasks.Where(t => t.Id == id).Select(t => new DueWork(DayOf(t.DueAt), t.RemainingHours)).ToList(), worked.GetValueOrDefault(id) / 60m));
    }

    /// <summary>
    /// The Claims Officer and the named reviewers belong to the claim itself. If one is away when their work is due, someone else
    /// takes that role over, with their own approval limit. It stays there afterwards, so a claim does not change hands twice.
    /// </summary>
    async Task HandOverWhileAway(Claim c)
    {
        DateOnly Due(TaskKind kind, int subject, int days, DateOnly? on = null) =>
            c.Tasks.FirstOrDefault(t => t.Status == WorkTaskStatus.Open && t.Kind == kind && t.SubjectId == subject) is { } open ? DayOf(open.DueAt) : on ?? CostRules.AddWorkdays(Today, days);

        foreach (var hold in c.ActiveHolds)
            if (Staff.FirstOrDefault(e => e.Id == hold.ReviewerId) is { } reviewer && Due(TaskKind.IndependentReview, hold.Id, 2) is var due && IsAway(reviewer, due)
                && await Replacement(e => ClaimRules.HoldReviewerBlock(this, c, hold, e) == null, reviewer, due) is { } next) (hold.Reviewer, hold.ReviewerId) = (next, next.Id);

        var review = c.Reviews.FirstOrDefault(r => r.CompletedAt == null);
        if (review != null && Staff.FirstOrDefault(e => e.Id == review.ReviewerId) is { } old && Due(TaskKind.CustomerReview, review.Id, 5) is var by && IsAway(old, by)
            && await Replacement(e => ClaimRules.CustomerReviewerBlock(this, c, e) == null, old, by) is { } other) (review.Reviewer, review.ReviewerId) = (other, other.Id);

        DateOnly? officerDue = c.Status switch
        {
            ClaimStatus.Review => Due(TaskKind.ReviewClaim, 0, 2),
            ClaimStatus.AwaitingEvidence => c.FollowUpOn is { } on && !c.Tasks.Any(t => t is { Status: WorkTaskStatus.Open, Kind: TaskKind.CollectEvidence, DueAgreed: true }) ? on : Due(TaskKind.CollectEvidence, 0, 5),
            ClaimStatus.Reconciled => Due(TaskKind.NotifyAndClose, 0, 2),
            ClaimStatus.Declined when review == null => Due(TaskKind.NotifyAndClose, 0, 2),
            _ => null,
        };
        if (officerDue is { } day && Staff.FirstOrDefault(e => e.Id == c.OfficerId) is { } officer && IsAway(officer, day)
            && await Replacement(e => e.Position == Position.ClaimsOfficer && !ClaimRules.Excluded(c, e), officer, day) is { } cover)
        {
            (c.Officer, c.OfficerId) = (cover, cover.Id);
            Log(c.Id, "Claims contact changed", $"{cover.Name} takes over the claim, because {officer.Name} is away.", AuditScope.Everyone);
        }

        async Task<Employee?> Replacement(Func<Employee, bool> may, Employee away, DateOnly due)
        {
            var here = Staff.Where(e => e.Id != away.Id && !IsAway(e, due) && may(e)).ToList();
            return here.Count == 0 ? null : await Choose(here, c, due, away);
        }
    }

    static void Assign(WorkTask task, Employee? to) { task.Assignee = to; task.AssigneeId = to?.Id; }

    public static DateTimeOffset EndOf(DateOnly day) => At(day, new TimeOnly(17, 0));
    public static DateTimeOffset StartOf(DateOnly day) => At(day, TimeOnly.MinValue);
    public DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Auckland).DateTime);

    static DateTimeOffset At(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time);
        return new DateTimeOffset(local, Auckland.GetUtcOffset(local)).ToUniversalTime();
    }

    IEnumerable<Wanted> WantedTasks(Claim c)
    {
        var officer = Staff.Where(e => e.Id == c.OfficerId).ToList();
        var held = c.ActiveHolds.Any();

        foreach (var hold in c.ActiveHolds)
            yield return new(TaskKind.IndependentReview, hold.Id, $"Independent review of {c.Reference}",
                "Every concern is resolved and the findings are recorded.", 2, Staff.Where(e => e.Id == hold.ReviewerId).ToList());

        // Money already sent is followed up at every stage, whatever Claims is doing.
        foreach (var p in c.Payments.Where(p => p.Status is PaymentStatus.Released or PaymentStatus.Unknown))
            yield return new(TaskKind.ConfirmPaymentResult, p.Id, $"Confirm the result of {p.Reference}", "The result is recorded under the original reference.", 1, FinanceStaff(c));

        switch (c.Status)
        {
            case ClaimStatus.Review:
                yield return new(TaskKind.ReviewClaim, 0, $"Review {c.Reference}", "The evidence is checked and a settlement or decline is proposed.", 2, officer);
                break;
            case ClaimStatus.AwaitingEvidence:
                yield return new(TaskKind.CollectEvidence, 0, $"Follow up missing evidence for {c.Reference}", "Every outstanding item is received or an alternative is accepted.", 5, officer, c.FollowUpOn);
                break;
            case ClaimStatus.AwaitingDecision when !held && c.CurrentProposal is { } p:
                yield return new(TaskKind.DecideClaim, p.Id, p.Status == ProposalStatus.NeedsAssessment ? $"Assess the decline of {c.Reference}" : $"Decide {c.Reference}",
                    "A decision with reasons is recorded, or the proposal is returned.", 1, Staff.Where(e => ClaimRules.DecisionBlock(this, c, p, e) == null).ToList());
                break;
            case ClaimStatus.Approved when !held && c.CurrentApproval is { } approval:
                foreach (var w in PaymentTasks(c, approval)) yield return w;
                break;
            case ClaimStatus.Reconciled:
                yield return new(TaskKind.NotifyAndClose, 0, $"Tell the customer and close {c.Reference}", "The customer notice is recorded and the claim is closed.", 2, officer);
                break;
            case ClaimStatus.Declined:
                if (c.Reviews.FirstOrDefault(r => r.CompletedAt == null) is { } review)
                    yield return new(TaskKind.CustomerReview, review.Id, $"Review the decline of {c.Reference}", "The outcome of the customer's review request is recorded.", 5, Staff.Where(e => e.Id == review.ReviewerId).ToList());
                else
                    yield return new(TaskKind.NotifyAndClose, 0, $"Tell the customer and close {c.Reference}", "The notice, with how to ask for a review, is recorded and the claim is closed.", 2, officer);
                break;
        }
    }

    /// <summary>A Finance Manager can stand in when no Finance Officer is left. Someone else still has to release.</summary>
    List<Employee> FinanceStaff(Claim c) => Staff.Where(e => e.Position is (Position.FinanceOfficer or Position.FinanceManager) && !ClaimRules.Excluded(c, e)).ToList();

    IEnumerable<Wanted> PaymentTasks(Claim c, Proposal approval)
    {
        var officers = FinanceStaff(c);
        foreach (var p in c.Payments.Where(p => p.Status is PaymentStatus.PendingReview or PaymentStatus.OnHold))
        {
            if (!PaymentRules.NeedsResolving(p, approval))
                yield return new(TaskKind.ReleasePayment, p.Id, $"Check and release {p.Reference}", "The payment is released, held or sent to the Head of Finance.", 1,
                    Staff.Where(e => PaymentRules.CheckerBlock(this, c, p, e) == null).ToList());
            else
                yield return new(TaskKind.ResolveHeldPayment, p.Id, $"Resolve held payment {p.Reference}", "The reason for the hold is resolved, or the instruction is cancelled.", 1, Staff.Where(e => PaymentRules.HeldPaymentBlock(c, p, e) == null).ToList());
        }
        var available = AuthorityRules.Available(approval.Amount!.Value, c.Payments);
        if (available > 0)
            yield return new(TaskKind.PreparePayment, approval.Id, $"Prepare payment for {c.Reference}", "A payment instruction is ready for an independent check.", 1, officers);
        else if (!c.Payments.Any(p => p.IsCommitted))
            yield return new(TaskKind.ReconcilePayments, approval.Id, $"Reconcile payments for {c.Reference}", available < 0
                ? "The overpayment is examined with Claims. No money is recovered automatically." : "Payments match the approved total and Claims is told.", 1, officers);
    }

    /// <summary>The lowest level that qualifies gets the work. Higher levels stay available if nobody else can act.</summary>
    static List<Employee> Preferred(IEnumerable<Employee> people)
    {
        var list = people.ToList();
        if (list.Count == 0) return list;
        var lowest = list.Min(e => e.Position);
        return list.Where(e => e.Position == lowest).ToList();
    }

    /// <summary>Who could take over an open task. Used when a manager reassigns it.</summary>
    public List<Employee> EligibleFor(Claim c, WorkTask task) => task.Kind switch
    {
        TaskKind.ReviewClaim or TaskKind.CollectEvidence or TaskKind.NotifyAndClose =>
            Staff.Where(e => e.Position == Position.ClaimsOfficer && !ClaimRules.Excluded(c, e)).ToList(),
        TaskKind.DecideClaim when c.CurrentProposal is { } p => Staff.Where(e => ClaimRules.DecisionBlock(this, c, p, e) == null).ToList(),
        TaskKind.IndependentReview => Staff.Where(e => ClaimRules.HoldReviewerBlock(this, c, c.Holds.First(h => h.Id == task.SubjectId), e) == null).ToList(),
        TaskKind.CustomerReview => Staff.Where(e => ClaimRules.CustomerReviewerBlock(this, c, e) == null).ToList(),
        TaskKind.ReleasePayment => Staff.Where(e => PaymentRules.CheckerBlock(this, c, c.Payments.First(p => p.Id == task.SubjectId), e) == null).ToList(),
        TaskKind.ResolveHeldPayment => Staff.Where(e => PaymentRules.HeldPaymentBlock(c, c.Payments.First(p => p.Id == task.SubjectId), e) == null).ToList(),
        TaskKind.DecideClaim => [],
        _ => FinanceStaff(c),
    };
}

public static class Access
{
    public static bool SeesClaims(Employee e) => e.Position == Position.CustomerServiceOfficer || AuthorityRules.IsClaims(e.Position) || AuthorityRules.IsFinance(e.Position);

    /// <summary>Finance only sees a claim once Claims has approved it at least once.</summary>
    public static bool CanOpen(Employee e, Claim c) =>
        e.Position == Position.CustomerServiceOfficer || AuthorityRules.IsClaims(e.Position)
        || AuthorityRules.IsFinance(e.Position) && c.Proposals.Any(p => p is { Kind: ProposalKind.Settlement, DecidedAt: not null, Status: ProposalStatus.Approved or ProposalStatus.Superseded });
}
