using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

public class Db(DbContextOptions<Db> options) : IdentityUserContext<Account, int>(options)
{
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Delegation> Delegations => Set<Delegation>();
    public DbSet<Skill> Skills => Set<Skill>();
    public DbSet<Absence> Absences => Set<Absence>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<InsurancePolicy> Policies => Set<InsurancePolicy>();
    public DbSet<Quote> Quotes => Set<Quote>();
    public DbSet<Claim> Claims => Set<Claim>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<WorkTask> Tasks => Set<WorkTask>();
    public DbSet<TimeEntry> TimeEntries => Set<TimeEntry>();
    public DbSet<SupplierFee> Fees => Set<SupplierFee>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<LedgerBatch> LedgerBatches => Set<LedgerBatch>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<LedgerClosing> LedgerClosings => Set<LedgerClosing>();
    public DbSet<Commitment> Commitments => Set<Commitment>();
    public DbSet<OvertimeRequest> Overtime => Set<OvertimeRequest>();
    public DbSet<WorkConcern> Concerns => Set<WorkConcern>();
    public DbSet<AuditEvent> Audit => Set<AuditEvent>();

    static readonly string[] Sequences = ["claim_number", "decision_number", "payment_number", "quote_number", "policy_number", "batch_number"];

    /// <summary>For example CLM-2026-0007. Taken from a database sequence, so two people never get the same one.</summary>
    public async Task<string> NextReference(string prefix, string sequence, int year)
    {
        var next = (await Database.SqlQuery<long>($"select nextval({sequence}::regclass) as \"Value\"").ToListAsync())[0];
        return $"{prefix}-{year}-{next:0000}";
    }

    /// <summary>Follows on from the preset HSE-1001 to HSE-1005. The letters say what is insured.</summary>
    public async Task<string> NextPolicyNumber(string prefix) => $"{prefix}-{2000 + (await Database.SqlQuery<long>($"select nextval('policy_number') as \"Value\"").ToListAsync())[0]}";

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<decimal>().HavePrecision(14, 2);
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        // Nothing in this system is removed by deleting something else.
        foreach (var key in builder.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
            key.DeleteBehavior = DeleteBehavior.Restrict;

        foreach (var name in Sequences) builder.HasSequence<int>(name);

        builder.Entity<Account>().HasIndex(a => a.EmployeeId).IsUnique();
        builder.Entity<Employee>().HasIndex(e => e.Number).IsUnique();
        builder.Entity<Employee>().HasIndex(e => e.Email).IsUnique();
        builder.Entity<Skill>().HasIndex(s => new { s.EmployeeId, s.Product }).IsUnique();
        builder.Entity<Absence>().HasOne(a => a.Employee).WithMany(e => e.Absences).HasForeignKey(a => a.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Absence>().HasOne(a => a.Cover).WithMany().HasForeignKey(a => a.CoverId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<Absence>().ToTable(t => t.HasCheckConstraint("ck_absence_period", "\"Until\" >= \"From\""));
        builder.Entity<InsurancePolicy>().HasIndex(p => p.Number).IsUnique();
        builder.Entity<InsurancePolicy>().Ignore(p => p.Latest);
        builder.Entity<InsurancePolicy>().HasOne<InsurancePolicy>().WithMany().HasForeignKey(p => p.RenewsId);
        builder.Entity<InsurancePolicy>().ToTable(t => t.HasCheckConstraint("ck_policy_period", "\"EndsOn\" >= \"StartsOn\""));
        builder.Entity<InsurancePolicy>().HasMany(p => p.Versions).WithOne().HasForeignKey(v => v.PolicyId);
        builder.Entity<PolicyVersion>().HasIndex(v => new { v.PolicyId, v.Number }).IsUnique();
        builder.Entity<Customer>().HasIndex(c => c.RequestId).IsUnique();
        builder.Entity<Quote>().HasIndex(q => q.Reference).IsUnique();
        builder.Entity<Quote>().HasIndex(q => q.RequestId).IsUnique();
        builder.Entity<Quote>().OwnsMany(q => q.Lines, l => l.ToJson());
        builder.Entity<AuditEvent>().HasIndex(a => a.CustomerId);
        builder.Entity<Claim>().HasIndex(c => c.Reference).IsUnique();
        builder.Entity<Claim>().HasIndex(c => c.RequestId).IsUnique();
        builder.Entity<Claim>().Ignore(c => c.ActiveHolds).Ignore(c => c.CurrentProposal).Ignore(c => c.CurrentApproval);
        builder.Entity<Proposal>().HasIndex(p => p.Reference).IsUnique();
        builder.Entity<Payment>().HasIndex(p => p.Reference).IsUnique();
        builder.Entity<Payment>().HasIndex(p => p.RequestId).IsUnique();
        builder.Entity<Payment>().Ignore(p => p.IsCommitted);
        builder.Entity<Payment>().HasOne<Proposal>().WithMany().HasForeignKey(p => p.ProposalId);
        builder.Entity<Payment>().ToTable(t => t.HasCheckConstraint("ck_payment_positive", "\"Amount\" > 0"));
        builder.Entity<WorkTask>().HasIndex(t => new { t.ClaimId, t.Kind, t.SubjectId }).IsUnique().HasFilter("\"Status\" = 'Open'");
        builder.Entity<TimeEntry>().HasIndex(e => e.RequestId).IsUnique();
        builder.Entity<TimeEntry>().HasIndex(e => new { e.EmployeeId, e.Date });
        builder.Entity<SupplierFee>().HasIndex(f => f.RequestId).IsUnique();
        builder.Entity<LedgerBatch>().HasIndex(b => b.Number).IsUnique();
        builder.Entity<LedgerEntry>().HasIndex(e => e.Source).IsUnique();
        builder.Entity<LedgerClosing>().HasIndex(c => c.Until).IsUnique();
        builder.Entity<SupplierFee>().ToTable(t => t.HasCheckConstraint("ck_fee_positive", "\"Amount\" > 0"));
        // One open request at a time, even if the button is pressed twice.
        builder.Entity<OvertimeRequest>().HasIndex(o => new { o.EmployeeId, o.Date }).IsUnique().HasFilter("\"Status\" = 'Waiting'");
        builder.Entity<WorkConcern>().HasIndex(c => new { c.EmployeeId, c.TaskId }).IsUnique().HasFilter("\"Status\" = 'Open'");
        builder.Entity<WorkConcern>().HasIndex(c => c.AppealsId).IsUnique();
        builder.Entity<ClaimExclusion>().HasIndex(x => new { x.ClaimId, x.EmployeeId, x.Reason }).IsUnique();
    }
}
