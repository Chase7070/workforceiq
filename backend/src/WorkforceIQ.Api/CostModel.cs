namespace WorkforceIQ.Api;

public enum FeeStatus { Waiting, Approved, Declined, Withdrawn, Reversed }

/// <summary>Hours that were actually worked. A correction adds a new entry and the original stays.</summary>
public class TimeEntry
{
    public int Id { get; set; }
    public Guid RequestId { get; set; }
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    /// <summary>The department that carried the cost on that day.</summary>
    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    public int? ClaimId { get; set; }
    public Claim? Claim { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly Finish { get; set; }
    public int BreakMinutes { get; set; }
    public int Minutes { get; set; }
    public string Note { get; set; } = "";
    /// <summary>The standard rate for the position when it was recorded, so a later change never rewrites old costs. Never sent to a page.</summary>
    public decimal HourlyCost { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public bool RecordedLate { get; set; }
    public int? ReplacesId { get; set; }
    public string CorrectionReason { get; set; } = "";
    public DateTimeOffset? ReplacedAt { get; set; }
}

/// <summary>What a supplier charges for helping with a claim, such as an assessor. Never part of the settlement.</summary>
public class SupplierFee
{
    public int Id { get; set; }
    public Guid RequestId { get; set; }
    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;
    public string Supplier { get; set; } = "";
    public string Invoice { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public DateOnly IncurredOn { get; set; }
    public FeeStatus Status { get; set; }
    public int RecordedById { get; set; }
    public Employee RecordedBy { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
    public int? DecidedById { get; set; }
    public Employee? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>A monthly amount for one department. It applies from its first month until a newer one takes over.</summary>
public class Budget
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    public DateOnly From { get; set; }
    public decimal Monthly { get; set; }
    public string Reason { get; set; } = "";
    public int SetById { get; set; }
    public Employee SetBy { get; set; } = null!;
    public DateTimeOffset SetAt { get; set; }
}
