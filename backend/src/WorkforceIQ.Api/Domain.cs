using Microsoft.AspNetCore.Identity;

namespace WorkforceIQ.Api;

public enum Position
{
    CustomerServiceOfficer, ClaimsOfficer, ClaimsManager, HeadOfClaims, ExecutiveApprover,
    FinanceOfficer, FinanceManager, HeadOfFinance, SystemAdministrator, Underwriter, HeadOfUnderwriting,
}

public enum DelegationKind { ClaimsDecision, PaymentRelease, Underwriting }

/// <summary>Review: the officer works on it. AwaitingDecision: a proposal waits for an authorised person.</summary>
public enum ClaimStatus { Review, AwaitingEvidence, AwaitingDecision, Approved, Declined, Reconciled, Closed }

public enum EvidenceStatus { Outstanding, Received, AlternativeAccepted }
public enum HoldReason { ConflictOfInterest, DisputedCoverage, DisputedCause, SuspectedIrregularity, InconsistentEvidence }
public enum ProposalKind { Settlement, Decline }
public enum ProposalStatus { NeedsAssessment, Pending, Approved, Returned, Superseded }
public enum PaymentStatus { PendingReview, OnHold, Released, Unknown, Paid, Failed, Cancelled }
public enum TaskKind { ReviewClaim, CollectEvidence, IndependentReview, DecideClaim, PreparePayment, ResolveHeldPayment, ReleasePayment, ConfirmPaymentResult, ReconcilePayments, NotifyAndClose, CustomerReview }
public enum WorkTaskStatus { Open, Done, Cancelled }
public enum ReviewOutcome { Upheld, Reopened }

public class Department { public int Id { get; set; } public string Name { get; set; } = ""; }

public class Employee
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public Position Position { get; set; }
    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    public int? ManagerId { get; set; }
    public Employee? Manager { get; set; }
    public bool Employed { get; set; } = true;
    public List<Delegation> Delegations { get; set; } = [];
    public List<Skill> Skills { get; set; } = [];
    public List<Absence> Absences { get; set; } = [];

    public bool AwayOn(DateOnly day) => Absences.Any(a => a.Includes(day));
}

/// <summary>A sign-in. Kept apart from the employee: an employed person can have a disabled account.</summary>
public class Account : IdentityUser<int>
{
    public int EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public bool Enabled { get; set; } = true;
}

/// <summary>Written personal authority. A job title alone never lets anyone approve or release.</summary>
public class Delegation
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public DelegationKind Kind { get; set; }
    /// <summary>Null means each case is an individual decision with no preset limit.</summary>
    public decimal? Limit { get; set; }
    public DateOnly ValidFrom { get; set; }
    /// <summary>Exclusive, like the policy dates. Null means open.</summary>
    public DateOnly? ValidUntil { get; set; }
    public string Reference { get; set; } = "";
}

public class Customer
{
    public int Id { get; set; }
    public Guid? RequestId { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    /// <summary>Goes up with every change, so nobody overwrites details they have not seen.</summary>
    public int Version { get; set; } = 1;
}

public class InsurancePolicy
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public Product Product { get; set; }
    /// <summary>The address of a house or its contents, or the car, for example "2018 Toyota Corolla, LKR482".</summary>
    public string InsuredItem { get; set; } = "";
    public DateOnly StartsOn { get; set; }
    /// <summary>Exclusive. Cancelling moves it forward.</summary>
    public DateOnly EndsOn { get; set; }
    public int? RenewsId { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string CancelReason { get; set; } = "";
    public decimal? Refund { get; set; }
    public List<PolicyVersion> Versions { get; set; } = [];

    public PolicyVersion Latest => Versions.MaxBy(v => v.Number)!;
    /// <summary>The cover on one day. Before the first day it is the first version.</summary>
    public PolicyVersion TermsOn(DateOnly day) => Versions.Where(v => v.From <= day).MaxBy(v => v.Number) ?? Versions.MinBy(v => v.Number)!;
    public string State(DateOnly today) => CancelledAt != null ? "Cancelled" : today < StartsOn ? "Upcoming" : today < EndsOn ? "Active" : "Ended";
}

public class Claim
{
    public int Id { get; set; }
    public string Reference { get; set; } = "";
    public Guid RequestId { get; set; }
    public int PolicyId { get; set; }
    public InsurancePolicy Policy { get; set; } = null!;
    public DateOnly ReceivedOn { get; set; }
    public DateOnly LossDate { get; set; }
    public string WhatHappened { get; set; } = "";
    public string AffectedAreas { get; set; } = "";
    public string Cause { get; set; } = "Unknown";
    public bool WaterDamage { get; set; }
    public string ContactChannel { get; set; } = "";
    public string ImmediateHelp { get; set; } = "";
    public ClaimStatus Status { get; set; }
    public int OfficerId { get; set; }
    public Employee Officer { get; set; } = null!;
    public DateOnly? FollowUpOn { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CustomerNotifiedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public List<EvidenceItem> Evidence { get; set; } = [];
    public List<ReviewHold> Holds { get; set; } = [];
    public List<Proposal> Proposals { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
    public List<ClaimExclusion> Exclusions { get; set; } = [];
    public List<CustomerReview> Reviews { get; set; } = [];
    public List<WorkTask> Tasks { get; set; } = [];

    public IEnumerable<ReviewHold> ActiveHolds => Holds.Where(h => h.ClearedAt == null);
    public Proposal? CurrentProposal => Proposals.Where(p => p.Status is ProposalStatus.Pending or ProposalStatus.NeedsAssessment).MaxBy(p => p.Id);
    /// <summary>The approval Finance may act on. A revision supersedes it at once.</summary>
    public Proposal? CurrentApproval => Proposals.Where(p => p is { Kind: ProposalKind.Settlement, Status: ProposalStatus.Approved }).MaxBy(p => p.Id);
}

public class EvidenceItem
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public string Name { get; set; } = "";
    public string WhyNeeded { get; set; } = "";
    public EvidenceStatus Status { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>An independent review that stops every decision. The details are restricted.</summary>
public class ReviewHold
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public HoldReason Reason { get; set; }
    public string Details { get; set; } = "";
    public int? ConflictedEmployeeId { get; set; }
    public Employee? ConflictedEmployee { get; set; }
    public int RaisedById { get; set; }
    public DateTimeOffset RaisedAt { get; set; }
    /// <summary>Null when no eligible reviewer exists. The hold then stays until one is found.</summary>
    public int? ReviewerId { get; set; }
    public Employee? Reviewer { get; set; }
    public string Findings { get; set; } = "";
    public bool? ConflictConfirmed { get; set; }
    public DateTimeOffset? ClearedAt { get; set; }
}

public enum ExclusionReason { ConflictUnderReview, ConflictConfirmed, MadeOriginalDecision, ReplacedForIndependence }

public class ClaimExclusion
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public int EmployeeId { get; set; }
    public ExclusionReason Reason { get; set; }
}

public class Proposal
{
    public int Id { get; set; }
    public string Reference { get; set; } = "";
    public int ClaimId { get; set; }
    public ProposalKind Kind { get; set; }
    /// <summary>Settlement: the full proposed total. Decline: what would be payable without the decline grounds. Null until assessed.</summary>
    public decimal? Amount { get; set; }
    public decimal? RepairEstimate { get; set; }
    public bool MayExceedTopBand { get; set; }
    public string Reasons { get; set; } = "";
    public string AssessmentNote { get; set; } = "";
    public string PayeeReference { get; set; } = "";
    public Position MinimumLevel { get; set; }
    public ProposalStatus Status { get; set; }
    public int PreparedById { get; set; }
    public Employee PreparedBy { get; set; } = null!;
    public DateTimeOffset PreparedAt { get; set; }
    public int? DecidedById { get; set; }
    public Employee? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string DecisionReason { get; set; } = "";
    public string DelegationReference { get; set; } = "";
    public int? ReplacesId { get; set; }
}

public class Payment
{
    public int Id { get; set; }
    public string Reference { get; set; } = "";
    public Guid RequestId { get; set; }
    public int ClaimId { get; set; }
    /// <summary>The approval this instruction was last checked against.</summary>
    public int ProposalId { get; set; }
    public decimal Amount { get; set; }
    public string PayeeReference { get; set; } = "";
    public bool PayeeDetailsChanged { get; set; }
    public string PayeeVerification { get; set; } = "";
    public PaymentStatus Status { get; set; }
    public string HoldReason { get; set; } = "";
    public bool Escalated { get; set; }
    /// <summary>Kept apart from HoldReason, so a later hold never hides it from the Head of Finance.</summary>
    public string EscalationReason { get; set; } = "";
    public int PreparedById { get; set; }
    public Employee PreparedBy { get; set; } = null!;
    public DateTimeOffset PreparedAt { get; set; }
    public int? ReleasedById { get; set; }
    public Employee? ReleasedBy { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public string ReleaseReason { get; set; } = "";
    public string DelegationReference { get; set; } = "";
    public DateTimeOffset? ResultAt { get; set; }
    public string ResultNote { get; set; } = "";
    public int? ReplacesId { get; set; }

    /// <summary>Unknown keeps its money committed: the original could still complete.</summary>
    public bool IsCommitted => Status is PaymentStatus.PendingReview or PaymentStatus.OnHold or PaymentStatus.Released or PaymentStatus.Unknown;
}

public class CustomerReview
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public string Grounds { get; set; } = "";
    public int RecordedById { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public int? ReviewerId { get; set; }
    public Employee? Reviewer { get; set; }
    public ReviewOutcome? Outcome { get; set; }
    public string Reasons { get; set; } = "";
    public DateTimeOffset? CompletedAt { get; set; }
}

public class WorkTask
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;
    public TaskKind Kind { get; set; }
    /// <summary>The hold, payment or review this is about, so the same work is never handed out twice.</summary>
    public int SubjectId { get; set; }
    public string Title { get; set; } = "";
    public string DoneWhen { get; set; } = "";
    public int? AssigneeId { get; set; }
    public Employee? Assignee { get; set; }
    public DateTimeOffset DueAt { get; set; }
    /// <summary>A manager agreed this day after a concern, so the automatic due day no longer replaces it.</summary>
    public bool DueAgreed { get; set; }
    /// <summary>A manager chose this person, so the program leaves the task with them for as long as they may do it and are at work.</summary>
    public bool Chosen { get; set; }
    /// <summary>The estimate still to do. Hours worked are recorded separately.</summary>
    public decimal RemainingHours { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public WorkTaskStatus Status { get; set; }
}

/// <summary>Append-only history. The database refuses updates and deletes.</summary>
public class AuditEvent
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    public int? ActorId { get; set; }
    public Employee? Actor { get; set; }
    public int? ClaimId { get; set; }
    public int? CustomerId { get; set; }
    public string Action { get; set; } = "";
    public string Detail { get; set; } = "";
    /// <summary>Sensitive notes. Only Finance, or Claims Managers and above, can read them.</summary>
    public string PrivateDetail { get; set; } = "";
    public PrivateTo PrivateTo { get; set; }
    /// <summary>Who may read it: everyone on the claim, Claims only, or the claim's money view.</summary>
    public AuditScope Scope { get; set; }
}

public enum PrivateTo { Nobody, Finance, ClaimsManagers }
public enum AuditScope { Everyone, Claims, ClaimsAndFinance, System, Insurance }
