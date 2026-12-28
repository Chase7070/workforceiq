using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

/// <summary>Invented people, customers and policies for a company that does not exist.</summary>
public static class Seed
{
    public static async Task Run(Db db, UserManager<Account> users, string password)
    {
        if (await db.Employees.AnyAsync()) { await Underwriting(db, users, password); return; }
        await using var tx = await db.Database.BeginTransactionAsync();
        Department service = new() { Name = "Customer Service" }, claims = new() { Name = "Claims" }, finance = new() { Name = "Finance" }, it = new() { Name = "Information Technology" }, executive = new() { Name = "Executive" };
        db.AddRange(service, claims, finance, it, executive);

        var number = 0;
        Employee Add(string name, Position position, Department department, Employee? manager, params (DelegationKind Kind, decimal? Limit)[] authority)
        {
            number++;
            var e = new Employee
            {
                Number = $"E{number:000}", Name = name, Email = name.ToLowerInvariant().Replace(' ', '.') + "@workforceiq.example", Position = position, Department = department, Manager = manager,
                Delegations = authority.Select(a => new Delegation { Kind = a.Kind, Limit = a.Limit, ValidFrom = new(2026, 1, 1), Reference = $"{(a.Kind == DelegationKind.ClaimsDecision ? "DC" : "DF")}-{number:000}" }).ToList(),
            };
            if (Staffing.HasSkills(e)) e.Skills.AddRange(Enum.GetValues<Product>().Select(p => new Skill { Product = p }));
            db.Employees.Add(e);
            return e;
        }

        var approver = Add("David Clark", Position.ExecutiveApprover, executive, null, (DelegationKind.ClaimsDecision, null));
        var headOfClaims = Add("Helen Moore", Position.HeadOfClaims, claims, approver, (DelegationKind.ClaimsDecision, 100_000m));
        var grace = Add("Grace Wilson", Position.ClaimsManager, claims, headOfClaims, (DelegationKind.ClaimsDecision, 25_000m));
        Add("Tom Fraser", Position.ClaimsManager, claims, headOfClaims, (DelegationKind.ClaimsDecision, 25_000m));
        Add("Liam Walker", Position.ClaimsOfficer, claims, grace, (DelegationKind.ClaimsDecision, 5_000m));
        Add("Ana Reid", Position.ClaimsOfficer, claims, grace, (DelegationKind.ClaimsDecision, 5_000m));
        Add("Mia Carter", Position.CustomerServiceOfficer, service, approver);
        var headOfFinance = Add("Sarah King", Position.HeadOfFinance, finance, approver, (DelegationKind.PaymentRelease, null));
        var ruby = Add("Ruby Evans", Position.FinanceManager, finance, headOfFinance, (DelegationKind.PaymentRelease, 20_000m));
        Add("Owen Scott", Position.FinanceManager, finance, headOfFinance, (DelegationKind.PaymentRelease, 10_000m));
        Add("Noah Bennett", Position.FinanceOfficer, finance, ruby);
        Add("Alex Young", Position.SystemAdministrator, it, approver);

        void Policy(string no, string customer, string address, int startYear, decimal insured, decimal excess) => db.Policies.Add(new InsurancePolicy
        {
            Number = no, InsuredItem = address, StartsOn = new(startYear, 7, 1), EndsOn = new(startYear + 1, 7, 1),
            Versions = [new() { Number = 1, From = new(startYear, 7, 1), SumInsured = insured, Excess = excess, Premium = 300 + insured * 0.0012m }],
            Customer = new() { Name = customer, Email = customer.ToLowerInvariant().Replace(' ', '.') + "@customer.example", Phone = "Not a real number" },
        });
        Policy("HSE-1001", "Olivia Turner", "14 Kowhai Lane, Mount Eden", 2026, 780_000m, 500m);
        Policy("HSE-1002", "James Harris", "8 Harbour View Road, Devonport", 2026, 1_150_000m, 1_000m);
        Policy("HSE-1003", "Chloe Martin", "27 Fernbank Street, Titirangi", 2026, 640_000m, 500m);
        Policy("HSE-1004", "Daniel Lee", "3 Orchard Close, Henderson", 2026, 590_000m, 750m);
        Policy("HSE-1005", "Emma Robinson", "61 Beach Parade, Orewa", 2025, 720_000m, 500m);
        await db.SaveChangesAsync();

        foreach (var e in await db.Employees.ToListAsync())
        {
            var made = await users.CreateAsync(new Account { UserName = e.Email, Email = e.Email, EmployeeId = e.Id, LockoutEnabled = true }, password);
            if (!made.Succeeded) throw new InvalidOperationException(string.Join(" ", made.Errors.Select(x => x.Description)));
        }
        await tx.CommitAsync();
        await Underwriting(db, users, password);
    }

    /// <summary>Added after the first version, so it also runs once on a database that already has the other people.</summary>
    static async Task Underwriting(Db db, UserManager<Account> users, string password)
    {
        if (await db.Employees.AnyAsync(e => e.Position == Position.HeadOfUnderwriting)) return;
        await using var tx = await db.Database.BeginTransactionAsync();
        var department = new Department { Name = "Underwriting" };
        Employee Person(string number, string name, Position position, decimal? limit) => new()
        {
            Number = number, Name = name, Email = name.ToLowerInvariant().Replace(' ', '.') + "@workforceiq.example", Position = position, Department = department,
            Delegations = [new() { Kind = DelegationKind.Underwriting, Limit = limit, ValidFrom = new(2026, 1, 1), Reference = $"DU-{number[1..]}" }],
        };
        var head = Person("E013", "Kate Morgan", Position.HeadOfUnderwriting, null);
        head.Manager = await db.Employees.FirstAsync(e => e.Position == Position.ExecutiveApprover);
        Employee priya = Person("E014", "Priya Shah", Position.Underwriter, 1_500_000m), ben = Person("E015", "Ben Foster", Position.Underwriter, 1_000_000m);
        priya.Manager = ben.Manager = head;
        db.AddRange(head, priya, ben);
        await db.SaveChangesAsync();
        foreach (var e in new[] { head, priya, ben })
        {
            var made = await users.CreateAsync(new Account { UserName = e.Email, Email = e.Email, EmployeeId = e.Id, LockoutEnabled = true }, password);
            if (!made.Succeeded) throw new InvalidOperationException(string.Join(" ", made.Errors.Select(x => x.Description)));
        }
        await tx.CommitAsync();
    }
}
