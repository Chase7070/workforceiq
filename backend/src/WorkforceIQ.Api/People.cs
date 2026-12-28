using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

/// <summary>Technical access only. The administrator can switch sign-in on and off, and sees no claims or money.</summary>
public class People(Desk desk, UserManager<Account> users)
{
    void OnlyAdministrator()
    {
        if (desk.Me.Position != Position.SystemAdministrator) throw Refuse.Forbidden("Only the System Administrator can manage access.");
    }

    public async Task<object> List()
    {
        OnlyAdministrator();
        var rows = await desk.Db.Users.AsNoTracking().OrderBy(a => a.Employee.Number)
            .Select(a => new { a.EmployeeId, a.Employee.Number, a.Employee.Name, a.Email, a.Employee.Position, Department = a.Employee.Department.Name, Manager = a.Employee.Manager!.Name, a.Enabled }).ToListAsync();
        return rows.Select(r => new { r.EmployeeId, r.Number, r.Name, r.Email, Title = Words.For(r.Position), r.Department, r.Manager, r.Enabled, Self = r.EmployeeId == desk.Me.Id });
    }

    public async Task SetAccess(int employeeId, bool enabled)
    {
        OnlyAdministrator();
        if (employeeId == desk.Me.Id) throw Refuse.Conflict("You cannot switch off your own access.");
        await using var tx = await desk.Db.Database.BeginTransactionAsync();
        var account = await desk.Db.Users.Include(a => a.Employee).FirstOrDefaultAsync(a => a.EmployeeId == employeeId) ?? throw Refuse.Missing();
        if (account.Enabled == enabled) return;
        account.Enabled = enabled;
        await users.UpdateSecurityStampAsync(account);
        desk.Log(null, enabled ? "Access switched on" : "Access switched off", account.Employee.Name, AuditScope.System);
        await desk.Db.SaveChangesAsync();
        await desk.LoadStaff();
        foreach (var id in await desk.Db.Claims.Where(c => c.Status != ClaimStatus.Closed).OrderBy(c => c.Id).Select(c => c.Id).ToListAsync()) await desk.Resync(id);
        await tx.CommitAsync();
    }
}
