namespace WorkforceIQ.Api;

public enum CommitmentKind { Meeting, Training, Leave, Other }
public enum OvertimeStatus { Waiting, Approved, Declined, Withdrawn }
public enum ConcernKind { TooMuchWork, TimeConflict, WaitingOnOthers, DisputedAllocation }
public enum ConcernStatus { Open, Answered, Withdrawn }
public enum ConcernOutcome { Rescheduled, Reassigned, NoChange }

/// <summary>Time that is already taken: a meeting, training or leave.</summary>
public class Commitment
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public CommitmentKind Kind { get; set; }
    public string Title { get; set; } = "";
    public DateOnly Date { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly Finish { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
}

public class OvertimeRequest
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public int? TaskId { get; set; }
    public WorkTask? Task { get; set; }
    public DateOnly Date { get; set; }
    public decimal Hours { get; set; }
    public string Reason { get; set; } = "";
    public string Alternatives { get; set; } = "";
    public DateTimeOffset RequestedAt { get; set; }
    public OvertimeStatus Status { get; set; }
    /// <summary>The most that may be worked. It can be less than was asked for.</summary>
    public decimal? ApprovedHours { get; set; }
    public TimeOnly? From { get; set; }
    public TimeOnly? To { get; set; }
    public int? DecidedById { get; set; }
    public Employee? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string DecisionReason { get; set; } = "";
}

/// <summary>An employee says a task cannot be done as planned. Only they and the managers who answer can read it.</summary>
public class WorkConcern
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public int TaskId { get; set; }
    public WorkTask Task { get; set; } = null!;
    /// <summary>Set when the person asks a more senior manager to look again at this earlier answer.</summary>
    public int? AppealsId { get; set; }
    public WorkConcern? Appeals { get; set; }
    public ConcernKind Kind { get; set; }
    public string Details { get; set; } = "";
    public string ProposedChange { get; set; } = "";
    /// <summary>What the figures said when it was raised.</summary>
    public decimal HoursNeeded { get; set; }
    public decimal HoursAvailable { get; set; }
    public DateTimeOffset RaisedAt { get; set; }
    public ConcernStatus Status { get; set; }
    public ConcernOutcome? Outcome { get; set; }
    public string Response { get; set; } = "";
    public DateOnly? ReviewOn { get; set; }
    public int? AnsweredById { get; set; }
    public Employee? AnsweredBy { get; set; }
    public DateTimeOffset? AnsweredAt { get; set; }
}
