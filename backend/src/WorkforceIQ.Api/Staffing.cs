using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

public record NewAbsence(DateOnly From, DateOnly Until, int? CoverId = null, int? EmployeeId = null);
public record NewSkills(Product[] Products);

/// <summary>Who is away, who covers, and who handles which insurance. It only serves the daily insurance work: no leave balances and no reasons.</summary>
public class Staffing(Desk desk)
{
    Db Db => desk.Db;

    public static bool HasSkills(Employee e) => e.Position is Position.ClaimsOfficer or Position.ClaimsManager;

    public static bool ReportsTo(Employee e, int managerId, IReadOnlyDictionary<int, Employee> everyone)
    {
        for (var next = e.ManagerId; next != null; next = everyone[next.Value].ManagerId)
            if (next == managerId) return true;
        return false;
    }

    async Task<Employee> MineOrMyTeams(int id)
    {
        var everyone = await Db.Employees.ToDictionaryAsync(e => e.Id);
        if (!everyone.TryGetValue(id, out var e) || !e.Employed || e.Id != desk.Me.Id && !ReportsTo(e, desk.Me.Id, everyone)) throw Refuse.Missing();
        return e;
    }

    /// <summary>A stand-in does the same job, or is the line manager. Standing in never raises anyone's approval limit.</summary>
    static bool MayCover(Employee away, Employee other) =>
        other.Id != away.Id && (other.Position == away.Position && other.DepartmentId == away.DepartmentId || other.Id == away.ManagerId && other.DepartmentId == away.DepartmentId);

    // ---------- days away ----------

    public async Task SetAway(NewAbsence r)
    {
        await using var tx = await Db.Database.BeginTransactionAsync();
        var e = await MineOrMyTeams(r.EmployeeId ?? desk.Me.Id);
        // One at a time, because a stand-in's own days away matter too.
        await Db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended('days away', 0))");
        await desk.LoadStaff();
        if (r.From < desk.Today || r.From > desk.Today.AddYears(1)) throw Refuse.Invalid("Choose a first day from today up to a year ahead.");
        if (r.Until < r.From || r.Until > r.From.AddDays(90)) throw Refuse.Invalid("The last day must be on or after the first day, and within 90 days of it.");
        if (await Db.Absences.AnyAsync(a => a.EmployeeId == e.Id && a.CancelledAt == null && a.From <= r.Until && a.Until >= r.From)) throw Refuse.Conflict("Some of these days are already recorded as away.");
        if (r.CoverId is { } id)
        {
            var cover = desk.Staff.FirstOrDefault(s => s.Id == id && MayCover(e, s)) ?? throw Refuse.Invalid("Choose someone with the same job, or the line manager.");
            if (cover.Absences.Any(a => a.From <= r.Until && a.Until >= r.From)) throw Refuse.Conflict($"{cover.Name} is away on some of these days too.");
        }
        Db.Absences.Add(new() { EmployeeId = e.Id, From = r.From, Until = r.Until, CoverId = r.CoverId, SetById = desk.Me.Id, SetAt = desk.Now });
        desk.Log(null, "Days away recorded", $"{e.Name}, {r.From:yyyy-MM-dd} to {r.Until:yyyy-MM-dd}.", AuditScope.System);
        await Db.SaveChangesAsync();
        await MoveWork(e.Id, r.From, r.Until);
        await tx.CommitAsync();
    }

    public async Task CancelAway(int id)
    {
        var a = await Find(id);
        a.CancelledAt = desk.Now;
        desk.Log(null, "Days away removed", $"{a.Employee.Name}, {a.From:yyyy-MM-dd} to {a.Until:yyyy-MM-dd}.", AuditScope.System);
        await Db.SaveChangesAsync();
    }

    /// <summary>Work that was due before the days away but was not finished in time.</summary>
    public async Task MoveLeft(int id)
    {
        var a = await Find(id);
        await using var tx = await Db.Database.BeginTransactionAsync();
        await MoveWork(a.EmployeeId, a.From, a.Until);
        await tx.CommitAsync();
    }

    async Task<Absence> Find(int id)
    {
        var a = await Db.Absences.Include(a => a.Employee).FirstOrDefaultAsync(a => a.Id == id && a.CancelledAt == null && a.Until >= desk.Today) ?? throw Refuse.Missing();
        await MineOrMyTeams(a.EmployeeId);
        return a;
    }

    /// <summary>Checks each claim again. The task list then finds someone who is at work, qualified and has time.</summary>
    async Task MoveWork(int employeeId, DateOnly from, DateOnly until)
    {
        await desk.LoadStaff();
        foreach (var claim in await Due(employeeId, from, until).Select(t => t.ClaimId).Distinct().Order().ToListAsync()) await desk.Resync(claim);
    }

    IQueryable<WorkTask> Due(int employeeId, DateOnly from, DateOnly until)
    {
        var (start, end) = (from <= desk.Today ? DateTimeOffset.MinValue : Desk.StartOf(from), Desk.StartOf(until.AddDays(1)));
        return Db.Tasks.Where(t => t.Status == WorkTaskStatus.Open && t.AssigneeId == employeeId && t.DueAt >= start && t.DueAt < end);
    }

    public async Task<List<object>> Periods(List<int> ids)
    {
        var found = await Db.Absences.AsNoTracking().Include(a => a.Employee).Include(a => a.Cover).Where(a => ids.Contains(a.EmployeeId) && a.CancelledAt == null && a.Until >= desk.Today).OrderBy(a => a.From).ThenBy(a => a.Id).ToListAsync();
        var rows = new List<object>();
        foreach (var a in found)
            rows.Add(new { a.Id, a.EmployeeId, Employee = a.Employee.Name, a.From, a.Until, Now = a.Includes(desk.Today), Cover = a.Cover?.Name, CoverAway = a.CoverId != null && await Db.Absences.AnyAsync(x => x.EmployeeId == a.CoverId && x.CancelledAt == null && x.From <= a.Until && x.Until >= a.From), Left = await Due(a.EmployeeId, a.From, a.Until).CountAsync() });
        return rows;
    }

    public async Task<List<object>> CoveringFor(int id) => (await Db.Absences.AsNoTracking().Where(a => a.CoverId == id && a.CancelledAt == null && a.Until >= desk.Today)
        .OrderBy(a => a.From).Select(a => new { a.Id, Employee = a.Employee.Name, a.From, a.Until, Clash = Db.Absences.Any(x => x.EmployeeId == id && x.CancelledAt == null && x.From <= a.Until && x.Until >= a.From) }).ToListAsync()).ToList<object>();

    /// <summary>For each person, who could stand in.</summary>
    public async Task<Dictionary<int, IEnumerable<object>>> CoverChoices(List<int> ids)
    {
        if (desk.Staff.Count == 0) await desk.LoadStaff();
        return desk.Staff.Where(e => ids.Contains(e.Id)).ToDictionary(e => e.Id, e => desk.Staff.Where(s => MayCover(e, s)).Select(s => (object)new { s.Id, s.Name, Position = Words.For(s.Position) }));
    }

    // ---------- skills ----------

    public async Task SetSkills(int employeeId, NewSkills r)
    {
        await using var tx = await Db.Database.BeginTransactionAsync();
        var e = await MineOrMyTeams(employeeId);
        if (e.Id == desk.Me.Id) throw Refuse.Forbidden("Your own manager changes this.");
        if (!HasSkills(e)) throw Refuse.Invalid("Only people who handle claims have this setting.");
        var products = (r.Products ?? []).Distinct().ToList();
        if (products.Count == 0) throw Refuse.Invalid("Choose at least one kind of insurance.");
        await Db.Database.ExecuteSqlAsync($"select 1 from \"Employees\" where \"Id\" = {e.Id} for no key update");
        var old = await Db.Skills.Where(s => s.EmployeeId == e.Id).ToListAsync();
        Db.Skills.RemoveRange(old.Where(s => !products.Contains(s.Product)));
        Db.Skills.AddRange(products.Where(p => old.All(s => s.Product != p)).Select(p => new Skill { EmployeeId = e.Id, Product = p }));
        desk.Log(null, "Kinds of claims changed", $"{e.Name}: {string.Join(", ", products.Order().Select(CoverRules.Word))}.", AuditScope.System);
        await Db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>Which Claims Officers handle each kind of insurance, over the whole department, because claims are shared out there.</summary>
    public async Task<List<object>?> Coverage()
    {
        if (!AuthorityRules.Reaches(desk.Me.Position, Position.ClaimsManager)) return null;
        if (desk.Staff.Count == 0) await desk.LoadStaff();
        var open = await Db.Claims.Where(c => c.Status != ClaimStatus.Closed).GroupBy(c => c.Policy.Product).ToDictionaryAsync(g => g.Key, g => g.Count());
        return Enum.GetValues<Product>().Select(p => (object)new
        {
            Product = p, Claims = open.GetValueOrDefault(p),
            People = desk.Staff.Where(e => e.Position == Position.ClaimsOfficer && e.Skills.Any(s => s.Product == p)).Select(e => new { e.Name, Away = e.AwayOn(desk.Today) }),
        }).ToList();
    }
}
