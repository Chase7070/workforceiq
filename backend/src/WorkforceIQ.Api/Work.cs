using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

public record NewCommitment(CommitmentKind Kind, string Title, DateOnly Date, TimeOnly Start, TimeOnly Finish);
public record Remaining(decimal Hours);
public record NewOvertime(DateOnly Date, decimal Hours, string Reason, string Alternatives, int? TaskId = null);
public record OvertimeDecision(bool Approve, string Reason, decimal? Hours = null, TimeOnly? From = null, TimeOnly? To = null);
public record NewConcern(int TaskId, ConcernKind Kind, string Details, string ProposedChange);
public record ConcernAppeal(string Reason);
public record ConcernAnswer(ConcernOutcome Outcome, string Response, DateOnly? DueOn = null, int? EmployeeId = null, DateOnly? ReviewOn = null);

/// <summary>
/// Hours, workload, overtime and concerns about work. Each change locks the employee it is about, so two answers to one
/// request, or two overlapping time entries, are handled one after the other.
/// </summary>
public class Work(Desk desk, ClaimActions claims, Staffing staffing)
{
    public const int DaysAhead = 10;
    const int DaysBack = 14;
    Db Db => desk.Db;
    Employee Me => desk.Me;

    // ---------- who answers, who can look ----------

    /// <summary>The line manager, or the next manager up who can currently sign in and is at work today.</summary>
    Employee? ManagerOf(Employee e)
    {
        var all = everyone!;
        for (var next = e.ManagerId; next != null; next = all[next.Value].ManagerId)
            if (desk.Staff.FirstOrDefault(s => s.Id == next) is { } manager && !manager.AwayOn(desk.Today)) return manager;
        return null;
    }

    bool ReportsTo(Employee e, int managerId) => Staffing.ReportsTo(e, managerId, everyone!);

    Dictionary<int, Employee>? everyone;

    async Task Load()
    {
        await desk.LoadStaff();
        everyone = await Db.Employees.Include(e => e.Department).ToDictionaryAsync(e => e.Id);
    }

    async Task Change(int employeeId, Func<Task> action)
    {
        await using var tx = await Db.Database.BeginTransactionAsync();
        await Db.Database.ExecuteSqlAsync($"select 1 from \"Employees\" where \"Id\" = {employeeId} for no key update");
        await Load();
        await action();
        await Db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>The manager for a first answer. For a second look, the next one above whoever answered first.</summary>
    Employee? Answerer(WorkConcern c) => c.Appeals?.AnsweredById is { } first ? ManagerOf(everyone![first]) : ManagerOf(everyone![c.EmployeeId]);

    void OnlyTheirManager(Employee e)
    {
        if (ManagerOf(everyone![e.Id])?.Id != Me.Id) throw Refuse.Missing();
    }

    void Log(string action, string detail) => desk.Log(null, action, detail, AuditScope.System);

    // ---------- workload ----------

    Task<Dictionary<int, List<DayLoad>>> Loads(List<int> ids, int days = DaysAhead) => desk.Loads(ids, days);

    /// <summary>The first day by which my own work no longer fits. Shown on My work.</summary>
    public async Task<DayLoad?> MyOverload() => (await Loads([Me.Id]))[Me.Id].FirstOrDefault(d => d.Short > 0);

    public async Task<int> Overloaded(List<int> ids) => (await Loads(ids)).Values.Count(plan => plan.Any(d => d.Short > 0));

    public Task AddCommitment(NewCommitment r) => Change(Me.Id, async () =>
    {
        CheckTimes(r.Start, r.Finish);
        if (r.Date < desk.Today || r.Date > desk.Today.AddYears(1)) throw Refuse.Invalid("Choose a day from today up to a year ahead.");
        if (await Db.Commitments.AnyAsync(c => c.EmployeeId == Me.Id && c.CancelledAt == null && c.Date == r.Date && c.Start == r.Start && c.Finish == r.Finish && c.Kind == r.Kind))
            throw Refuse.Conflict("This is already in your calendar, so it is not deducted twice.");
        Db.Commitments.Add(new() { EmployeeId = Me.Id, Kind = r.Kind, Title = ClaimActions.Text(r.Title, "what it is", 200), Date = r.Date, Start = r.Start, Finish = r.Finish });
    });

    public Task CancelCommitment(int id) => Change(Me.Id, async () =>
    {
        var c = await Db.Commitments.FirstOrDefaultAsync(c => c.Id == id && c.EmployeeId == Me.Id && c.CancelledAt == null) ?? throw Refuse.Missing();
        c.CancelledAt = desk.Now;
    });

    /// <summary>POL-006 §2.1: update the remaining estimate as things change. Hours worked are recorded separately.</summary>
    public Task SetRemaining(int taskId, Remaining r) => Change(Me.Id, async () => (await MyOpenTask(taskId)).RemainingHours = CheckRemaining(r.Hours));

    async Task<WorkTask> MyOpenTask(int id) => await Db.Tasks.Include(t => t.Claim).FirstOrDefaultAsync(t => t.Id == id && t.AssigneeId == Me.Id && t.Status == WorkTaskStatus.Open)
        ?? throw Refuse.Invalid("Choose one of your open tasks.");

    static decimal CheckRemaining(decimal hours) => hours is >= 0 and <= 200 && decimal.Round(hours, 2) == hours ? hours : throw Refuse.Invalid("Enter the hours left, from 0 to 200.");

    static void CheckTimes(TimeOnly start, TimeOnly finish)
    {
        if (finish <= start) throw Refuse.Invalid("The finish must be later than the start. For work past midnight, add one entry for each day.");
    }

    // ---------- overtime ----------

    public Task RequestOvertime(NewOvertime r) => Change(Me.Id, async () =>
    {
        if (ManagerOf(everyone![Me.Id]) == null) throw Refuse.Conflict("Nobody is above you to approve this. Record the hours you work.");
        if (r.Date < desk.Today || r.Date > desk.Today.AddDays(60)) throw Refuse.Invalid("Ask before you work. Hours already worked go in your time record.");
        CheckOvertime(r.Hours);
        if (r.TaskId is { } id) await MyOpenTask(id);
        if (await Db.Overtime.AnyAsync(o => o.EmployeeId == Me.Id && o.Date == r.Date && o.Status == OvertimeStatus.Waiting)) throw Refuse.Conflict("A request for this day is already waiting. Withdraw it first if the estimate changed.");
        Db.Overtime.Add(new() { EmployeeId = Me.Id, TaskId = r.TaskId, Date = r.Date, Hours = r.Hours, Reason = ClaimActions.Text(r.Reason, "the reason", 1000), Alternatives = ClaimActions.Text(r.Alternatives, "what else you considered", 1000), RequestedAt = desk.Now, Status = OvertimeStatus.Waiting });
        Log("Overtime requested", $"{r.Hours:0.##} hours on {r.Date:yyyy-MM-dd}.");
    });

    static void CheckOvertime(decimal hours)
    {
        if (hours is < 0.25m or > 12 || decimal.Round(hours, 2) != hours) throw Refuse.Invalid("Enter between a quarter of an hour and 12 hours.");
    }

    public Task WithdrawOvertime(int id) => Change(Me.Id, async () =>
    {
        var o = await Db.Overtime.FirstOrDefaultAsync(o => o.Id == id && o.EmployeeId == Me.Id) ?? throw Refuse.Missing();
        if (o.Status != OvertimeStatus.Waiting) throw Refuse.Conflict("This request already has an answer.");
        o.Status = OvertimeStatus.Withdrawn;
    });

    public async Task DecideOvertime(int id, OvertimeDecision r)
    {
        var employeeId = await Db.Overtime.Where(o => o.Id == id).Select(o => (int?)o.EmployeeId).FirstOrDefaultAsync() ?? throw Refuse.Missing();
        await Change(employeeId, async () =>
        {
            var o = await Db.Overtime.Include(o => o.Employee).FirstAsync(o => o.Id == id);
            OnlyTheirManager(o.Employee);
            if (o.Status != OvertimeStatus.Waiting) throw Refuse.Conflict("This request already has an answer, or was withdrawn.");
            o.DecisionReason = ClaimActions.Text(r.Reason, "the reason", 1000);
            if (r.Approve)
            {
                if (o.Date < desk.Today) throw Refuse.Conflict("The day has passed, so this cannot be approved in advance any more. The hours worked stay in the time record.");
                o.ApprovedHours = r.Hours ?? throw Refuse.Invalid("Enter the most hours that may be worked.");
                CheckOvertime(o.ApprovedHours.Value);
                if (o.ApprovedHours > o.Hours) throw Refuse.Invalid("You cannot approve more than was asked for.");
                if (r.From is not { } from || r.To is not { } to) throw Refuse.Invalid("Enter the time window for the extra work.");
                CheckTimes(from, to);
                if (CostRules.Minutes(from, to) < o.ApprovedHours * 60) throw Refuse.Invalid("The time window is shorter than the hours you approve.");
                if (o.Date == desk.Today && from < desk.TimeNow) throw Refuse.Conflict("Part of this time has passed already. Choose a start from now on. Hours already worked stay in the time record.");
                (o.From, o.To) = (from, to);
            }
            o.Status = r.Approve ? OvertimeStatus.Approved : OvertimeStatus.Declined;
            o.DecidedById = Me.Id;
            o.DecidedAt = desk.Now;
            Log(r.Approve ? "Overtime approved" : "Overtime declined", $"{o.Employee.Name}, {o.Date:yyyy-MM-dd}.");
        });
    }

    // ---------- concerns ----------

    /// <summary>All my work due by a day, and the hours free until then.</summary>
    async Task<(decimal Needed, decimal Available)> HoursBy(DateOnly due)
    {
        var plan = (await Loads([Me.Id], Math.Clamp(due.DayNumber - desk.Today.DayNumber + 1, DaysAhead, 90)))[Me.Id];
        var until = plan.Where(d => d.Date <= due).DefaultIfEmpty(plan[0]).ToList();
        return (until.Sum(d => d.Due), until.Sum(d => d.Available));
    }

    public Task RaiseConcern(NewConcern r) => Change(Me.Id, async () =>
    {
        if (ManagerOf(everyone![Me.Id]) == null) throw Refuse.Conflict("Nobody is above you to answer this.");
        var task = await MyOpenTask(r.TaskId);
        if (await Db.Concerns.AnyAsync(c => c.TaskId == task.Id && c.EmployeeId == Me.Id && c.Status == ConcernStatus.Open)) throw Refuse.Conflict("Your concern about this task is already waiting for an answer.");
        var (needed, available) = await HoursBy(desk.DayOf(task.DueAt));
        Db.Concerns.Add(new()
        {
            EmployeeId = Me.Id, TaskId = task.Id, Kind = r.Kind, Details = ClaimActions.Text(r.Details, "what the problem is", 1000), ProposedChange = ClaimActions.Text(r.ProposedChange, "the change you suggest", 1000),
            HoursNeeded = needed, HoursAvailable = available, RaisedAt = desk.Now, Status = ConcernStatus.Open,
        });
        Log("Work concern raised", task.Title);
    });

    public Task WithdrawConcern(int id) => Change(Me.Id, async () =>
    {
        var c = await Db.Concerns.FirstOrDefaultAsync(c => c.Id == id && c.EmployeeId == Me.Id) ?? throw Refuse.Missing();
        if (c.Status != ConcernStatus.Open) throw Refuse.Conflict("This concern already has an answer.");
        c.Status = ConcernStatus.Withdrawn;
    });

    /// <summary>Not happy with the answer: one more look by the next manager up. The first answer stays on record.</summary>
    public Task Appeal(int id, ConcernAppeal r) => Change(Me.Id, async () =>
    {
        var first = await Db.Concerns.Include(c => c.Task).FirstOrDefaultAsync(c => c.Id == id && c.EmployeeId == Me.Id) ?? throw Refuse.Missing();
        if (AppealBlock(first) is { } no) throw no;
        if (await Db.Concerns.AnyAsync(c => c.AppealsId == id)) throw Refuse.Conflict("You already asked for a second look.");
        // The first answer may have moved the day, so count again.
        var (needed, available) = await HoursBy(desk.DayOf(first.Task.DueAt));
        Db.Concerns.Add(new()
        {
            EmployeeId = Me.Id, TaskId = first.TaskId, AppealsId = first.Id, Kind = first.Kind, Details = ClaimActions.Text(r.Reason, "why you want a second look", 1000), ProposedChange = first.ProposedChange,
            HoursNeeded = needed, HoursAvailable = available, RaisedAt = desk.Now, Status = ConcernStatus.Open,
        });
        Log("Second look asked for", first.Task.Title);
    });

    RuleException? AppealBlock(WorkConcern c) =>
        c.Status != ConcernStatus.Answered || c.AppealsId != null ? Refuse.Conflict("Only a first answer can be looked at again.")
        : c.Task.Status != WorkTaskStatus.Open || c.Task.AssigneeId != c.EmployeeId ? Refuse.Conflict("The task is finished or is no longer with you.")
        : ManagerOf(everyone![c.AnsweredById!.Value]) == null ? Refuse.Conflict("Nobody is above the manager who answered.") : null;

    /// <summary>POL-006 §3.2. The change to the task and the written answer are saved together.</summary>
    public async Task AnswerConcern(int id, ConcernAnswer r)
    {
        var about = await Db.Concerns.Where(c => c.Id == id).Select(c => new { c.EmployeeId, c.TaskId, c.Task.ClaimId }).FirstOrDefaultAsync() ?? throw Refuse.Missing();
        await Load();
        if (Answerer(await Db.Concerns.AsNoTracking().Include(c => c.Appeals).FirstAsync(c => c.Id == id))?.Id != Me.Id) throw Refuse.Missing();
        await desk.Change(about.ClaimId, async claim =>
        {
            await Db.Database.ExecuteSqlAsync($"select 1 from \"Employees\" where \"Id\" = {about.EmployeeId} for no key update");
            var c = await Db.Concerns.FirstAsync(c => c.Id == id);
            await Db.Entry(c).ReloadAsync();
            if (c.Status != ConcernStatus.Open) throw Refuse.Conflict("This concern already has an answer, or was withdrawn.");
            var task = claim.Tasks.First(t => t.Id == c.TaskId);
            if (r.Outcome != ConcernOutcome.NoChange && (task.Status != WorkTaskStatus.Open || task.AssigneeId != c.EmployeeId)) throw Refuse.Conflict("The task is finished or is no longer with this person, so there is nothing left to change.");
            if (r.Outcome == ConcernOutcome.Rescheduled)
            {
                if (ClaimRules.Excluded(claim, Me)) throw Refuse.Forbidden("You cannot change work on this claim because your independence is in question.");
                if (r.DueOn is not { } due || due < desk.Today || due > desk.Today.AddDays(60)) throw Refuse.Invalid("Choose a new due day within the next 60 days.");
                if (due <= desk.DayOf(task.DueAt)) throw Refuse.Invalid("Choose a day later than the current one.");
                task.DueAt = Desk.EndOf(due);
                task.DueAgreed = true;
                desk.Log(claim.Id, "Due day changed", $"{task.Title} is now due on {due:d MMM yyyy}.", ClaimActions.CanBeSeenByFinance(task) ? AuditScope.ClaimsAndFinance : AuditScope.Claims);
            }
            if (r.Outcome == ConcernOutcome.Reassigned)
                await claims.Move(claim, task, r.EmployeeId ?? throw Refuse.Invalid("Choose who takes the task."), "Changed by the manager.", false);
            if (r.ReviewOn is { } review && review < desk.Today) throw Refuse.Invalid("The next check must be today or later.");
            c.Response = ClaimActions.Text(r.Response, "your answer and the reasons", 1000);
            c.Outcome = r.Outcome;
            c.ReviewOn = r.ReviewOn;
            c.Status = ConcernStatus.Answered;
            c.AnsweredById = Me.Id;
            c.AnsweredAt = desk.Now;
            Log("Work concern answered", task.Title);
            return [];
        });
    }

    // ---------- pages ----------

    record Extra(int EmployeeId, DateOnly Date, decimal Worked, decimal Hours, decimal Approved);

    async Task<List<Extra>> ExtraHours(List<int> ids, DateOnly from, DateOnly to)
    {
        var worked = await Db.TimeEntries.Where(e => ids.Contains(e.EmployeeId) && e.ReplacedAt == null && e.Date >= from && e.Date <= to)
            .GroupBy(e => new { e.EmployeeId, e.Date }).Select(g => new { g.Key.EmployeeId, g.Key.Date, Minutes = g.Sum(e => e.Minutes) }).ToListAsync();
        var approved = await Db.Overtime.Where(o => ids.Contains(o.EmployeeId) && o.Status == OvertimeStatus.Approved && o.Date >= from && o.Date <= to).Select(o => new { o.EmployeeId, o.Date, o.ApprovedHours }).ToListAsync();
        return worked.Select(w => new Extra(w.EmployeeId, w.Date, w.Minutes / 60m, WorkRules.Extra(w.Date, w.Minutes), approved.Where(a => a.EmployeeId == w.EmployeeId && a.Date == w.Date).Sum(a => a.ApprovedHours ?? 0))).ToList();
    }

    public async Task<(decimal Hours, decimal WithoutApproval)> ExtraTotals(List<int> ids, DateOnly from, DateOnly to)
    {
        var extra = await ExtraHours(ids, from, to);
        return (extra.Sum(x => x.Hours), extra.Sum(x => Math.Max(0, x.Hours - x.Approved)));
    }

    public async Task<object> Mine()
    {
        await Load();
        var since = desk.Today.AddDays(-DaysBack);
        var tasks = await Db.Tasks.AsNoTracking().Where(t => t.AssigneeId == Me.Id && t.Status == WorkTaskStatus.Open).OrderBy(t => t.DueAt).ThenBy(t => t.Id)
            .Select(t => new { t.Id, t.Title, t.DueAt, t.ClaimId, t.RemainingHours, Late = t.DueAt < desk.Now, Concern = Db.Concerns.Any(c => c.TaskId == t.Id && c.EmployeeId == Me.Id && c.Status == ConcernStatus.Open) }).ToListAsync();
        return new
        {
            desk.Today, Manager = ManagerOf(everyone![Me.Id])?.Name, HasTeam = everyone.Values.Any(e => e.Employed && ReportsTo(e, Me.Id)), Plan = (await Loads([Me.Id]))[Me.Id], Tasks = tasks,
            Commitments = await Db.Commitments.AsNoTracking().Where(c => c.EmployeeId == Me.Id && c.CancelledAt == null && c.Date >= desk.Today).OrderBy(c => c.Date).ThenBy(c => c.Start).Select(c => new { c.Id, c.Kind, c.Title, c.Date, c.Start, c.Finish }).ToListAsync(),
            Extra = (await ExtraHours([Me.Id], since, desk.Today)).Where(x => x.Hours > 0).OrderByDescending(x => x.Date).Select(x => new { x.Date, x.Hours, x.Approved }),
            Overtime = await Overtime(o => o.EmployeeId == Me.Id && (o.Date >= since || o.Status == OvertimeStatus.Waiting)),
            Concerns = await Concerns(c => c.EmployeeId == Me.Id),
            Away = await staffing.Periods([Me.Id]), Covers = await staffing.CoverChoices([Me.Id]), Covering = await staffing.CoveringFor(Me.Id),
        };
    }

    async Task<List<object>> Overtime(System.Linq.Expressions.Expression<Func<OvertimeRequest, bool>> which) => (await Db.Overtime.AsNoTracking().Where(which).OrderByDescending(o => o.Id).Take(50)
        .Select(o => new { o.Id, o.EmployeeId, Employee = o.Employee.Name, Task = o.Task!.Title, o.Date, o.Hours, o.Reason, o.Alternatives, o.RequestedAt, o.Status, o.ApprovedHours, o.From, o.To, DecidedBy = o.DecidedBy!.Name, o.DecisionReason }).ToListAsync()).ToList<object>();

    async Task<List<object>> Concerns(System.Linq.Expressions.Expression<Func<WorkConcern, bool>> which)
    {
        var found = await Db.Concerns.AsNoTracking().Include(c => c.Employee).Include(c => c.Task).Include(c => c.AnsweredBy).Include(c => c.Appeals).ThenInclude(a => a!.AnsweredBy).Where(which).OrderByDescending(c => c.Id).Take(50).ToListAsync();
        var again = await Db.Concerns.Where(c => c.AppealsId != null).Select(c => c.AppealsId!.Value).ToListAsync();
        return found.Select(c => (object)new
        {
            c.Id, c.EmployeeId, Employee = c.Employee.Name, c.TaskId, Task = c.Task.Title, c.Task.DueAt, c.Kind, c.Details, c.ProposedChange, c.HoursNeeded, c.HoursAvailable, c.RaisedAt, c.Status, c.Outcome, c.Response, c.ReviewOn,
            AnsweredBy = c.AnsweredBy?.Name, c.AnsweredAt, WaitingFor = c.Status == ConcernStatus.Open ? Answerer(c)?.Name : null,
            Earlier = c.Appeals == null ? null : new { c.Appeals.Details, c.Appeals.Response, By = c.Appeals.AnsweredBy!.Name },
            CanAppeal = c.EmployeeId == Me.Id && !again.Contains(c.Id) && AppealBlock(c) == null,
        }).ToList();
    }

    /// <summary>Everyone whose requests come to me now, which includes people whose own manager is away.</summary>
    List<int> AnswersFor() => everyone!.Values.Where(e => e.Employed && ManagerOf(e)?.Id == Me.Id).Select(e => e.Id).ToList();

    public async Task<int> Waiting()
    {
        await Load();
        var ids = AnswersFor();
        return (ids.Count == 0 ? 0 : await Db.Overtime.CountAsync(o => ids.Contains(o.EmployeeId) && o.Status == OvertimeStatus.Waiting)) + (await MyConcerns()).Count;
    }

    /// <summary>Open concerns that are mine to answer now.</summary>
    async Task<List<WorkConcern>> MyConcerns() =>
        (await Db.Concerns.AsNoTracking().Include(c => c.Appeals).Include(c => c.Task).Where(c => c.Status == ConcernStatus.Open).ToListAsync()).Where(c => Answerer(c)?.Id == Me.Id).ToList();

    public async Task<object> Team()
    {
        await Load();
        var team = everyone!.Values.Where(e => e.Employed && ReportsTo(e, Me.Id)).OrderBy(e => e.DepartmentId).ThenBy(e => e.Id).ToList();
        if (team.Count == 0) throw Refuse.Forbidden("Nobody reports to you.");
        var ids = team.Select(e => e.Id).ToList();
        var loads = await Loads(ids);
        var openClaims = await Db.Claims.Where(c => c.Status != ClaimStatus.Closed && ids.Contains(c.OfficerId)).GroupBy(c => c.OfficerId).ToDictionaryAsync(g => g.Key, g => g.Count());
        var openTasks = await Db.Tasks.Where(t => t.Status == WorkTaskStatus.Open && t.AssigneeId != null && ids.Contains(t.AssigneeId.Value)).GroupBy(t => t.AssigneeId!.Value).ToDictionaryAsync(g => g.Key, g => g.Count());
        var skills = (await Db.Skills.AsNoTracking().Where(s => ids.Contains(s.EmployeeId)).ToListAsync()).ToLookup(s => s.EmployeeId);
        var answers = AnswersFor();
        var since = desk.Today.AddDays(-DaysBack);
        var concerns = await MyConcerns();
        var open = concerns.Select(c => c.Id).ToList();
        var options = new Dictionary<int, object>();
        foreach (var c in concerns)
        {
            var claim = (await desk.Load(c.Task.ClaimId))!;
            var task = claim.Tasks.First(t => t.Id == c.TaskId);
            var mine = task.Status == WorkTaskStatus.Open && task.AssigneeId == c.EmployeeId;
            options[c.Id] = new { CanChange = mine && !ClaimRules.Excluded(claim, Me), People = mine && ClaimActions.CanReassign(Me, task) && !ClaimRules.Excluded(claim, Me) ? await desk.Suggest(claim, task) : null };
        }
        return new
        {
            desk.Today,
            // Managers see hours and days only. Why someone is away is never asked.
            People = team.Select(e => new
            {
                e.Id, e.Name, Title = Words.For(e.Position), Department = e.Department.Name, Plan = loads[e.Id],
                Claims = Staffing.HasSkills(e) ? openClaims.GetValueOrDefault(e.Id) : (int?)null, Tasks = openTasks.GetValueOrDefault(e.Id),
                Skills = Staffing.HasSkills(e) ? skills[e.Id].Select(s => s.Product).Order() : null,
            }),
            Away = await staffing.Periods(ids), Covers = await staffing.CoverChoices(ids), Coverage = await staffing.Coverage(),
            Overtime = await Overtime(o => answers.Contains(o.EmployeeId) && o.Status == OvertimeStatus.Waiting),
            Concerns = await Concerns(c => open.Contains(c.Id)), Options = options,
            FollowUps = await Concerns(c => c.AnsweredById == Me.Id && c.ReviewOn != null && c.ReviewOn >= since),
            Extra = (await ExtraHours(ids, since, desk.Today)).Where(x => x.Hours > x.Approved).OrderByDescending(x => x.Date).Select(x => new { Employee = everyone[x.EmployeeId].Name, x.Date, x.Hours, x.Approved }),
        };
    }
}
