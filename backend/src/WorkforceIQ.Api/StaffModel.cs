namespace WorkforceIQ.Api;

/// <summary>A kind of insurance this person usually handles claims for. It guides who gets work, and never gives permission to approve anything.</summary>
public class Skill
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Product Product { get; set; }
}

/// <summary>Whole days on which someone does not work, and who looks after their claims. The reason is not asked for or stored.</summary>
public class Absence
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public DateOnly From { get; set; }
    /// <summary>The last day away.</summary>
    public DateOnly Until { get; set; }
    public int? CoverId { get; set; }
    public Employee? Cover { get; set; }
    public int SetById { get; set; }
    public DateTimeOffset SetAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }

    public bool Includes(DateOnly day) => CancelledAt == null && From <= day && day <= Until;
}
