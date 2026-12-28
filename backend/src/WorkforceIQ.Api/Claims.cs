using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

public record RegisterClaim(Guid RequestId, int PolicyId, DateOnly LossDate, string WhatHappened, string AffectedAreas, string ContactChannel, string? Cause = null, bool WaterDamage = false, bool PlumberAttended = false, string? ImmediateHelp = null, bool PoliceReport = false);
public record EvidenceRequest(DateOnly FollowUpOn, List<NewEvidence>? NewItems = null);
public record NewEvidence(string Name, string WhyNeeded);
public record EvidenceUpdate(EvidenceStatus Status, string Note);
public record RaiseHold(HoldReason Reason, string Details, int? ConflictedEmployeeId = null);
public record ClearHold(string Findings, bool? ConflictConfirmed = null);
public record NewProposal(ProposalKind Kind, string Reasons, decimal? Amount = null, decimal? RepairEstimate = null, bool MayExceedTopBand = false, string? PayeeReference = null);
public record Assessment(decimal Amount, string Note);
public record Reason(string Text);
public record ReviewResult(ReviewOutcome Outcome, string Reasons);

/// <summary>Who may do what to a claim. Each check returns the reason for refusing, or null. The screen and the server use the same checks.</summary>
public static class ClaimRules
{
    public static bool Excluded(Claim c, Employee e) => c.Exclusions.Any(x => x.EmployeeId == e.Id);

    const string ExcludedText = "You cannot work on this claim because your independence is in question or you made the original decision.";
    const string HeldText = "An independent review is open. Every decision waits until it is cleared.";

    /// <summary>Day-to-day handling: the assigned officer, or a more senior Claims person.</summary>
    public static RuleException? HandlerBlock(Claim c, Employee e, params ClaimStatus[] during)
    {
        if (e.Id != c.OfficerId && !AuthorityRules.Reaches(e.Position, Position.ClaimsManager)) return Refuse.Forbidden("Only the assigned Claims Officer or a Claims Manager can do this.");
        if (Excluded(c, e)) return Refuse.Forbidden(ExcludedText);
        return during.Contains(c.Status) ? null : Refuse.Conflict("The claim is no longer at the right stage for this. Reload to see where it is.");
    }

    public static RuleException? ProposeBlock(Claim c, Employee e)
    {
        if (HandlerBlock(c, e, ClaimStatus.Review, ClaimStatus.AwaitingEvidence) is { } no) return no;
        if (c.ActiveHolds.Any()) return Refuse.Conflict(HeldText);
        if (c.Evidence.Any(i => i.Status == EvidenceStatus.Outstanding)) return Refuse.Conflict("Some evidence is still outstanding. Missing evidence is never a reason to decline by itself.");
        return null;
    }

    public static RuleException? DecisionBlock(Desk desk, Claim c, Proposal p, Employee e)
    {
        if (!AuthorityRules.IsClaims(e.Position)) return Refuse.Forbidden("Only Claims can decide a claim.");
        if (c.Status != ClaimStatus.AwaitingDecision || c.CurrentProposal?.Id != p.Id) return Refuse.Conflict("This proposal is no longer waiting for a decision. Reload to see the latest one.");
        if (Excluded(c, e)) return Refuse.Forbidden(ExcludedText);
        if (c.ActiveHolds.Any()) return Refuse.Conflict(HeldText);
        if (c.Evidence.Any(i => i.Status == EvidenceStatus.Outstanding)) return Refuse.Conflict("Some evidence is still outstanding.");
        if (!AuthorityRules.Reaches(e.Position, p.MinimumLevel)) return Refuse.Forbidden($"This needs at least the {Words.For(p.MinimumLevel)} level.");
        if (AuthorityRules.Current(e.Delegations, DelegationKind.ClaimsDecision, p.Amount ?? 0, desk.Today) == null)
            return Refuse.Forbidden("Your current written delegation does not cover this amount.");
        return null;
    }

    /// <summary>POL-003 §§3.1–3.4. One level above the person involved, and never someone already working on the claim.</summary>
    public static RuleException? HoldReviewerBlock(Desk desk, Claim c, ReviewHold h, Employee e)
    {
        var minimum = h.ConflictedEmployee?.Position switch
        {
            Position.ClaimsManager => Position.HeadOfClaims,
            Position.HeadOfClaims or Position.ExecutiveApprover => Position.ExecutiveApprover,
            _ => Position.ClaimsManager,
        };
        if (!AuthorityRules.Reaches(e.Position, minimum)) return Refuse.Forbidden($"This review needs at least the {Words.For(minimum)} level.");
        if (Excluded(c, e) || e.Id == h.RaisedById || e.Id == h.ConflictedEmployeeId || e.Id == c.OfficerId
            || c.Proposals.Any(p => p.Status != ProposalStatus.Returned && (p.PreparedById == e.Id || p.DecidedById == e.Id))) return Refuse.Forbidden("This person is not independent of the claim.");
        if (AuthorityRules.Current(e.Delegations, DelegationKind.ClaimsDecision, 0, desk.Today) == null) return Refuse.Forbidden("This person has no current Claims delegation.");
        return null;
    }

    public static RuleException? CustomerReviewerBlock(Desk desk, Claim c, Employee e)
    {
        var decline = c.Proposals.Where(p => p is { Kind: ProposalKind.Decline, Status: ProposalStatus.Approved }).MaxBy(p => p.Id);
        if (decline == null) return Refuse.Conflict("There is no decline to review.");
        if (!AuthorityRules.Reaches(e.Position, decline.MinimumLevel)) return Refuse.Forbidden($"This review needs at least the {Words.For(decline.MinimumLevel)} level.");
        if (Excluded(c, e) || decline.DecidedById == e.Id || decline.PreparedById == e.Id) return Refuse.Forbidden("The reviewer must be independent of the original decision.");
        if (AuthorityRules.Current(e.Delegations, DelegationKind.ClaimsDecision, decline.Amount ?? 0, desk.Today) == null) return Refuse.Forbidden("This person has no current delegation for this amount.");
        return null;
    }
}

public class ClaimActions(Desk desk)
{
    public static string Text(string? value, string what, int max = 2000)
    {
        var text = value?.Trim() ?? "";
        if (text.Length == 0) throw Refuse.Invalid($"Enter {what}.");
        if (text.Length > max) throw Refuse.Invalid($"Keep {what} under {max} characters.");
        return text;
    }

    static void Check(RuleException? refusal) { if (refusal != null) throw refusal; }

    // ---------- registration ----------

    public async Task<int> Register(RegisterClaim r)
    {
        var db = desk.Db;
        if (desk.Me.Position != Position.CustomerServiceOfficer && !AuthorityRules.IsClaims(desk.Me.Position)) throw Refuse.Forbidden("Only Customer Service or Claims can register a claim.");
        if (r.RequestId == Guid.Empty) throw Refuse.Invalid("The request has no identifier. Reload the page and try again.");
        if (r.LossDate > desk.Today) throw Refuse.Invalid("The loss date cannot be in the future.");
        var claim = new Claim
        {
            RequestId = r.RequestId, PolicyId = r.PolicyId, LossDate = r.LossDate, ReceivedOn = desk.Today, CreatedAt = desk.Now,
            WhatHappened = Text(r.WhatHappened, "what happened"), AffectedAreas = Text(r.AffectedAreas, "the affected areas", 500),
            Cause = string.IsNullOrWhiteSpace(r.Cause) ? "Unknown" : Text(r.Cause, "the cause", 500), WaterDamage = r.WaterDamage,
            ContactChannel = Text(r.ContactChannel, "how to contact the customer", 200), ImmediateHelp = r.ImmediateHelp?.Trim() ?? "", Status = ClaimStatus.Review,
        };
        if (claim.ImmediateHelp.Length > 500) throw Refuse.Invalid("Keep the immediate help under 500 characters.");

        await using var tx = await db.Database.BeginTransactionAsync();
        // The same form sent twice waits here, then gets the claim the first one made.
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({r.RequestId.ToString()}, 0))");
        if (await db.Claims.Where(c => c.RequestId == r.RequestId).Select(c => (int?)c.Id).FirstOrDefaultAsync() is { } existing) return existing;
        claim.Policy = await db.Policies.Include(p => p.Customer).FirstOrDefaultAsync(p => p.Id == r.PolicyId) ?? throw Refuse.Invalid("Choose a policy.");

        await desk.LoadStaff();
        claim.Officer = await desk.Choose(desk.Staff.Where(e => e.Position == Position.ClaimsOfficer).ToList(), claim, CostRules.AddWorkdays(desk.Today, 2)) ?? throw Refuse.Conflict("No Claims Officer is available.");
        claim.Reference = await db.NextReference("CLM", "claim_number", desk.Today.Year);
        claim.Evidence.Add(new() { Name = "Photographs of the damage", WhyNeeded = "Shows what was damaged and how badly." });
        claim.Evidence.Add(claim.Policy.Product == Product.Contents
            ? new() { Name = "List of damaged or missing items", WhyNeeded = "Says what each item was, how old it was and what it cost." }
            : new() { Name = "Itemised repair estimate", WhyNeeded = "Needed before repair work can be valued." });
        if (r.PoliceReport) claim.Evidence.Add(new() { Name = "Police report number", WhyNeeded = "Shows that the theft or damage was reported." });
        if (r is { WaterDamage: true, PlumberAttended: true }) claim.Evidence.Add(new() { Name = "Plumber's report or invoice", WhyNeeded = "Describes where the water came from and the work done." });
        db.Claims.Add(claim);
        await db.SaveChangesAsync();
        desk.Log(claim.Id, "Claim registered", $"Assigned to {claim.Officer.Name}. Registration confirms receipt only.", AuditScope.Everyone);

        if (r.LossDate < claim.Policy.StartsOn || r.LossDate >= claim.Policy.EndsOn)
            await AddHold(claim, HoldReason.DisputedCoverage, $"The loss date {r.LossDate:yyyy-MM-dd} is outside the policy period {claim.Policy.StartsOn:yyyy-MM-dd} to {claim.Policy.EndsOn:yyyy-MM-dd}.", null);
        await db.SaveChangesAsync();
        await desk.SyncTasks(claim, []);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return claim.Id;
    }

    // ---------- evidence ----------

    public Task RequestEvidence(int id, EvidenceRequest r) => desk.Change(id, c =>
    {
        Check(ClaimRules.HandlerBlock(c, desk.Me, ClaimStatus.Review, ClaimStatus.AwaitingEvidence));
        if (r.FollowUpOn < desk.Today) throw Refuse.Invalid("Choose a follow-up date from today onwards.");
        foreach (var item in r.NewItems ?? [])
            c.Evidence.Add(new() { Name = Text(item.Name, "the name of each item", 200), WhyNeeded = Text(item.WhyNeeded, "why each item is needed", 500) });
        var missing = c.Evidence.Where(i => i.Status == EvidenceStatus.Outstanding).Select(i => i.Name).ToList();
        if (missing.Count == 0) throw Refuse.Invalid("Nothing is outstanding. Add the item you need first.");
        c.Status = ClaimStatus.AwaitingEvidence;
        c.FollowUpOn = r.FollowUpOn;
        desk.Log(c.Id, "Evidence requested", $"{string.Join(", ", missing)}. Follow up on {r.FollowUpOn:yyyy-MM-dd}.", AuditScope.Everyone);
        return [];
    });

    public static bool OfficerMayAcceptAlternative(EvidenceItem item) => item.Name == "Photographs of the damage";

    public Task UpdateEvidence(int id, int itemId, EvidenceUpdate r) => desk.Change(id, c =>
    {
        Check(ClaimRules.HandlerBlock(c, desk.Me, ClaimStatus.Review, ClaimStatus.AwaitingEvidence));
        var item = c.Evidence.FirstOrDefault(i => i.Id == itemId) ?? throw Refuse.Missing();
        if (item.Status != EvidenceStatus.Outstanding) throw Refuse.Conflict("This item is already recorded.");
        if (r.Status is not (EvidenceStatus.Received or EvidenceStatus.AlternativeAccepted)) throw Refuse.Invalid("Choose received or alternative accepted.");
        if (r.Status == EvidenceStatus.AlternativeAccepted && !OfficerMayAcceptAlternative(item) && !AuthorityRules.Reaches(desk.Me.Position, Position.ClaimsManager))
            throw Refuse.Forbidden("Only a Claims Manager can accept an alternative for this item.");
        item.Status = r.Status;
        item.Note = Text(r.Note, r.Status == EvidenceStatus.Received ? "what was received" : "why the alternative is good enough", 500);
        desk.Log(c.Id, r.Status == EvidenceStatus.Received ? "Evidence received" : "Alternative evidence accepted", $"{item.Name}: {item.Note}", AuditScope.Claims);
        if (c.Status != ClaimStatus.AwaitingEvidence || c.Evidence.Any(i => i.Status == EvidenceStatus.Outstanding)) return [];
        c.Status = ClaimStatus.Review;
        c.FollowUpOn = null;
        return [TaskKind.CollectEvidence];
    });

    // ---------- independent review ----------

    async Task AddHold(Claim c, HoldReason reason, string details, Employee? conflicted)
    {
        var hold = new ReviewHold { ClaimId = c.Id, Reason = reason, Details = details, ConflictedEmployee = conflicted, ConflictedEmployeeId = conflicted?.Id, RaisedById = desk.Me.Id, RaisedAt = desk.Now };
        c.Holds.Add(hold);
        if (conflicted != null) Exclude(c, conflicted.Id, ExclusionReason.ConflictUnderReview);
        await PickReviewers(c);
        desk.Log(c.Id, "Claim put on hold", hold.Reviewer == null ? "Independent review needed. No eligible reviewer is available, so the hold stays."
            : "Independent review needed. No decision can be made until it is cleared.", AuditScope.Everyone);
    }

    /// <summary>Gives every open hold an eligible reviewer. A new conflict can rule out the one already chosen.</summary>
    async Task PickReviewers(Claim c)
    {
        foreach (var hold in c.ActiveHolds)
        {
            var eligible = desk.Staff.Where(e => ClaimRules.HoldReviewerBlock(desk, c, hold, e) == null).ToList();
            if (eligible.Any(e => e.Id == hold.ReviewerId)) continue;
            hold.Reviewer = await desk.Choose(eligible, c, CostRules.AddWorkdays(desk.Today, 2));
            hold.ReviewerId = hold.Reviewer?.Id;
        }
    }

    static void Exclude(Claim c, int employeeId, ExclusionReason reason)
    {
        if (!c.Exclusions.Any(x => x.EmployeeId == employeeId && x.Reason == reason)) c.Exclusions.Add(new() { ClaimId = c.Id, EmployeeId = employeeId, Reason = reason });
    }

    public static RuleException? RaiseHoldBlock(Claim c, Employee e)
    {
        if (!AuthorityRules.IsClaims(e.Position)) return Refuse.Forbidden("Only Claims can put a claim on hold.");
        return c.Status is ClaimStatus.Closed or ClaimStatus.Reconciled or ClaimStatus.Declined ? Refuse.Conflict("There is no open decision or payment left to hold.") : null;
    }

    public Task Raise(int id, RaiseHold r) => desk.Change(id, async c =>
    {
        Check(RaiseHoldBlock(c, desk.Me));
        var details = Text(r.Details, "what you observed");
        Employee? person = null;
        if (r.Reason == HoldReason.ConflictOfInterest)
        {
            person = await desk.Db.Employees.FirstOrDefaultAsync(e => e.Id == r.ConflictedEmployeeId);
            if (person == null || !AuthorityRules.IsClaims(person.Position)) throw Refuse.Invalid("Choose the Claims person whose independence is in question.");
            if (c.ActiveHolds.Any(h => h.ConflictedEmployeeId == person.Id)) throw Refuse.Conflict("This conflict is already being reviewed.");
        }
        await AddHold(c, r.Reason, details, person);
        return [];
    });

    public static RuleException? ClearHoldBlock(Desk desk, Claim c, ReviewHold h, Employee e)
    {
        if (h.ReviewerId != e.Id) return Refuse.Forbidden("Only the assigned independent reviewer can clear this hold.");
        if (h.ClearedAt != null) return Refuse.Conflict("This hold is already cleared.");
        return ClaimRules.HoldReviewerBlock(desk, c, h, e);
    }

    public Task Clear(int id, int holdId, ClearHold r) => desk.Change(id, async c =>
    {
        var hold = c.Holds.FirstOrDefault(h => h.Id == holdId) ?? throw Refuse.Missing();
        Check(ClearHoldBlock(desk, c, hold, desk.Me));
        var findings = Text(r.Findings, "the findings and the evidence for them");
        if (hold.ConflictedEmployeeId is { } personId)
        {
            hold.ConflictConfirmed = r.ConflictConfirmed ?? throw Refuse.Invalid("Say whether the conflict is confirmed.");
            desk.Db.RemoveRange(c.Exclusions.Where(x => x.EmployeeId == personId && x.Reason == ExclusionReason.ConflictUnderReview).ToList());
            c.Exclusions.RemoveAll(x => x.EmployeeId == personId && x.Reason == ExclusionReason.ConflictUnderReview);
            if (r.ConflictConfirmed.Value)
            {
                Exclude(c, personId, ExclusionReason.ConflictConfirmed);
                await RemoveInfluence(c, personId);
            }
        }
        hold.Findings = findings;
        hold.ClearedAt = desk.Now;
        desk.Log(c.Id, "Hold cleared", c.ActiveHolds.Any() ? "Another review is still open, so the claim stays on hold." : "The claim can continue. Clearing a hold does not approve anything.", AuditScope.Everyone);
        await PickReviewers(c);
        return [TaskKind.IndependentReview];
    });

    /// <summary>Someone who is off the claim cannot stay its Claims Officer, or the last task would go to a person who may not do it.</summary>
    async Task HandOver(Claim c, int personId)
    {
        if (c.OfficerId != personId) return;
        c.Officer = await desk.Choose(desk.Staff.Where(e => e.Position == Position.ClaimsOfficer && !ClaimRules.Excluded(c, e)).ToList(), c, CostRules.AddWorkdays(desk.Today, 2))
            ?? throw Refuse.Conflict("No independent Claims Officer is available to take over this claim.");
        c.OfficerId = c.Officer.Id;
        desk.Log(c.Id, "Claims contact changed", $"{c.Officer.Name} takes over the claim.", AuditScope.Everyone);
    }

    /// <summary>A confirmed conflict takes the person off the claim, and undoes any open proposal or approval they made.</summary>
    async Task RemoveInfluence(Claim c, int personId)
    {
        await HandOver(c, personId);
        var active = c.CurrentProposal ?? c.CurrentApproval;
        if (active == null || active.PreparedById != personId && active.DecidedById != personId) return;
        if (active.Status == ProposalStatus.Approved) WithdrawApproval(c, active, "The approval was withdrawn after an independence review.");
        else active.Status = ProposalStatus.Returned;
        c.Status = ClaimStatus.Review;
        desk.Log(c.Id, "Proposal withdrawn", "A new, independent proposal and decision are needed.", AuditScope.Claims);
    }

    // ---------- proposal and decision ----------

    public Task Propose(int id, NewProposal r) => desk.Change(id, async c =>
    {
        Check(ClaimRules.ProposeBlock(c, desk.Me));
        await AddProposal(c, r, null);
        return [TaskKind.ReviewClaim, TaskKind.CollectEvidence];
    });

    async Task AddProposal(Claim c, NewProposal r, Proposal? replaces)
    {
        var p = new Proposal
        {
            ClaimId = c.Id, Kind = r.Kind, Amount = r.Amount, RepairEstimate = r.RepairEstimate, Reasons = Text(r.Reasons, "the reasons"),
            PreparedBy = desk.Me, PreparedById = desk.Me.Id, PreparedAt = desk.Now, Status = ProposalStatus.Pending,
            ReplacesId = replaces?.Id ?? c.Proposals.Where(x => x.DecidedAt != null).MaxBy(x => x.Id)?.Id,
        };
        if (r.RepairEstimate is { } estimate) AuthorityRules.CheckAmount(estimate, allowZero: true);
        if (r.Kind == ProposalKind.Settlement)
        {
            CheckLimit(c, AuthorityRules.CheckAmount(r.Amount ?? throw Refuse.Invalid("Enter the full proposed settlement.")));
            p.PayeeReference = Text(r.PayeeReference, "the payee reference", 60);
            p.MinimumLevel = AuthorityRules.MinimumForSettlement(r.Amount.Value);
        }
        else if (r.Kind == ProposalKind.Decline)
        {
            Check(DeclineBlock(c));
            if (r.Amount is { } assessed) CheckLimit(c, AuthorityRules.CheckAmount(assessed, allowZero: true));
            else p.Status = ProposalStatus.NeedsAssessment;
            p.MayExceedTopBand = r.MayExceedTopBand && r.Amount == null;
            p.MinimumLevel = AuthorityRules.MinimumForDecline(r.Amount, p.MayExceedTopBand);
        }
        else throw Refuse.Invalid("Choose a settlement or a decline.");
        p.Reference = await desk.Db.NextReference("DEC", "decision_number", desk.Today.Year);
        c.Proposals.Add(p);
        c.Status = ClaimStatus.AwaitingDecision;
        c.FollowUpOn = null;
        desk.Log(c.Id, r.Kind == ProposalKind.Settlement ? "Settlement proposed" : "Decline proposed",
            $"{p.Reference}. {(p.Amount is { } a ? Words.Money(a) : "Not yet assessed")}. Needs at least the {Words.For(p.MinimumLevel)} level.", AuditScope.Claims);
    }

    static void CheckLimit(Claim c, decimal amount)
    {
        var insured = c.Policy.TermsOn(c.LossDate).SumInsured;
        if (amount > insured) throw Refuse.Invalid($"This is above the sum insured of {Words.Money(insured)} on the day of the loss.");
    }

    /// <summary>A decline cannot make money disappear. Everything already sent or set aside is settled first.</summary>
    static RuleException? DeclineBlock(Claim c) =>
        c.Payments.Any(p => p.Status == PaymentStatus.Paid) ? Refuse.Conflict("Money was already paid on this claim, so it cannot be declined. Propose the settlement that should stand instead.")
        : c.Payments.Any(p => p.IsCommitted) ? Refuse.Conflict("A payment on this claim is still open. Finance must confirm its result or cancel it before the claim can be declined.") : null;

    static Proposal Find(Claim c, int proposalId) => c.Proposals.FirstOrDefault(p => p.Id == proposalId) ?? throw Refuse.Missing();

    public Task Assess(int id, int proposalId, Assessment r) => desk.Change(id, c =>
    {
        var p = Find(c, proposalId);
        Check(ClaimRules.DecisionBlock(desk, c, p, desk.Me));
        if (p.Status != ProposalStatus.NeedsAssessment) throw Refuse.Conflict("This proposal already has an assessed amount.");
        CheckLimit(c, AuthorityRules.CheckAmount(r.Amount, allowZero: true));
        p.Amount = r.Amount;
        p.AssessmentNote = Text(r.Note, "how you assessed the amount");
        p.Status = ProposalStatus.Pending;
        p.MinimumLevel = AuthorityRules.MinimumForDecline(r.Amount, p.MayExceedTopBand);
        desk.Log(c.Id, "Potential settlement assessed", $"{p.Reference}. {Words.Money(r.Amount)}. Needs at least the {Words.For(p.MinimumLevel)} level.", AuditScope.Claims);
        return [];
    });

    public Task Decide(int id, int proposalId, Reason r) => desk.Change(id, c =>
    {
        var p = Find(c, proposalId);
        Check(ClaimRules.DecisionBlock(desk, c, p, desk.Me));
        if (p.Status == ProposalStatus.NeedsAssessment) throw Refuse.Conflict("Record the potential settlement first. A decline cannot be decided without it.");
        if (p.Kind == ProposalKind.Decline) Check(DeclineBlock(c));
        p.DecisionReason = Text(r.Text, "the reasons for your decision");
        p.Status = ProposalStatus.Approved;
        p.DecidedBy = desk.Me;
        p.DecidedById = desk.Me.Id;
        p.DecidedAt = desk.Now;
        p.DelegationReference = AuthorityRules.Current(desk.Me.Delegations, DelegationKind.ClaimsDecision, p.Amount!.Value, desk.Today)!.Reference;
        c.Status = p.Kind == ProposalKind.Settlement ? ClaimStatus.Approved : ClaimStatus.Declined;
        c.CustomerNotifiedAt = null;
        if (p.Kind == ProposalKind.Settlement) desk.Log(c.Id, "Settlement approved", $"{p.Reference}. {Words.Money(p.Amount.Value)}. Sent to Finance.", AuditScope.ClaimsAndFinance);
        else desk.Log(c.Id, "Claim declined", $"{p.Reference}. The customer can ask for an independent review.", AuditScope.Everyone);
        return [TaskKind.DecideClaim];
    });

    public Task Return(int id, int proposalId, Reason r) => desk.Change(id, c =>
    {
        var p = Find(c, proposalId);
        Check(ClaimRules.DecisionBlock(desk, c, p, desk.Me));
        p.Status = ProposalStatus.Returned;
        p.DecisionReason = Text(r.Text, "what needs to change");
        c.Status = ClaimStatus.Review;
        desk.Log(c.Id, "Proposal returned", $"{p.Reference}. {p.DecisionReason}", AuditScope.Claims);
        return [TaskKind.DecideClaim];
    });

    // ---------- revision ----------

    public static RuleException? ReviseBlock(Claim c, Employee e) =>
        ClaimRules.HandlerBlock(c, e, ClaimStatus.Approved, ClaimStatus.Reconciled) ?? (c.ActiveHolds.Any() ? Refuse.Conflict("An independent review is open. Wait until it is cleared.") : null);

    /// <summary>POL-003 §4.3. Any change after approval stops payment and needs a whole new decision, even a decrease.</summary>
    public Task Revise(int id, NewProposal r) => desk.Change(id, async c =>
    {
        Check(ReviseBlock(c, desk.Me));
        if (r.Kind != ProposalKind.Settlement) throw Refuse.Invalid("Enter the full revised settlement.");
        var approval = c.CurrentApproval!;
        if (r.Amount == approval.Amount && r.RepairEstimate == approval.RepairEstimate && r.PayeeReference?.Trim() == approval.PayeeReference) throw Refuse.Invalid("Nothing has changed from the approved settlement.");
        WithdrawApproval(c, approval, "The settlement is being revised.");
        await AddProposal(c, r, approval);
        return [];
    });

    void WithdrawApproval(Claim c, Proposal approval, string why)
    {
        approval.Status = ProposalStatus.Superseded;
        foreach (var payment in c.Payments.Where(p => p.Status is PaymentStatus.PendingReview or PaymentStatus.OnHold))
        {
            payment.Status = PaymentStatus.OnHold;
            payment.HoldReason = why;
        }
        desk.Log(c.Id, "Approval withdrawn", $"{approval.Reference} no longer supports any payment. {why} Finance is told to stop.", AuditScope.ClaimsAndFinance);
    }

    // ---------- customer review and closing ----------

    public static RuleException? RequestReviewBlock(Claim c, Employee e)
    {
        if (e.Position != Position.CustomerServiceOfficer && !AuthorityRules.IsClaims(e.Position)) return Refuse.Forbidden("Only Customer Service or Claims can record this.");
        if (c.Status != ClaimStatus.Declined) return Refuse.Conflict("Only a declined claim that is still open can be reviewed.");
        return c.Reviews.Any(r => r.CompletedAt == null) ? Refuse.Conflict("A review is already open.") : null;
    }

    public Task RequestReview(int id, Reason r) => desk.Change(id, async c =>
    {
        Check(RequestReviewBlock(c, desk.Me));
        var review = new CustomerReview { ClaimId = c.Id, Grounds = Text(r.Text, "the customer's grounds"), RecordedById = desk.Me.Id, RecordedAt = desk.Now };
        var eligible = desk.Staff.Where(e => ClaimRules.CustomerReviewerBlock(desk, c, e) == null).ToList();
        review.Reviewer = await desk.Choose(eligible, c, CostRules.AddWorkdays(desk.Today, 5));
        review.ReviewerId = review.Reviewer?.Id;
        c.Reviews.Add(review);
        desk.Log(c.Id, "Customer asked for a review", review.Reviewer == null ? "No independent reviewer is available yet." : "An independent reviewer is assigned. This does not authorise payment.", AuditScope.Everyone);
        return [];
    });

    public Task CompleteReview(int id, int reviewId, ReviewResult r) => desk.Change(id, c =>
    {
        var review = c.Reviews.FirstOrDefault(x => x.Id == reviewId) ?? throw Refuse.Missing();
        if (review.ReviewerId != desk.Me.Id) throw Refuse.Forbidden("Only the assigned independent reviewer can record the outcome.");
        if (review.CompletedAt != null || c.Status != ClaimStatus.Declined) throw Refuse.Conflict("This review is already complete.");
        Check(ClaimRules.CustomerReviewerBlock(desk, c, desk.Me));
        if (!Enum.IsDefined(r.Outcome)) throw Refuse.Invalid("Choose an outcome.");
        review.Reasons = Text(r.Reasons, "the reasons");
        review.Outcome = r.Outcome;
        review.CompletedAt = desk.Now;
        c.CustomerNotifiedAt = null;
        if (r.Outcome == ReviewOutcome.Upheld)
        {
            desk.Log(c.Id, "Decline confirmed on review", "The customer must be told the outcome.", AuditScope.Everyone);
            return [TaskKind.CustomerReview];
        }
        var decline = c.Proposals.Last(p => p is { Kind: ProposalKind.Decline, Status: ProposalStatus.Approved });
        decline.Status = ProposalStatus.Superseded;
        Exclude(c, decline.DecidedById!.Value, ExclusionReason.MadeOriginalDecision);
        c.Status = ClaimStatus.Review;
        desk.Log(c.Id, "Claim reopened on review", "A new proposal and a new independent decision are needed before any payment.", AuditScope.Everyone);
        return [TaskKind.CustomerReview];
    });

    public static RuleException? CloseBlock(Claim c, Employee e) => ClaimRules.HandlerBlock(c, e, ClaimStatus.Reconciled, ClaimStatus.Declined)
        ?? (c.Reviews.Any(r => r.CompletedAt == null) ? Refuse.Conflict("The customer's review is still open.") : c.Payments.Any(p => p.IsCommitted) ? Refuse.Conflict("A payment is still open.") : null);

    public Task Close(int id, Reason r) => desk.Change(id, c =>
    {
        Check(CloseBlock(c, desk.Me));
        var notice = Text(r.Text, "how and when the customer was told", 1000);
        c.CustomerNotifiedAt = c.ClosedAt = desk.Now;
        c.Status = ClaimStatus.Closed;
        desk.Log(c.Id, "Customer told and claim closed", notice, AuditScope.Everyone);
        return [TaskKind.NotifyAndClose];
    });

    // ---------- reassignment ----------

    public static bool CanReassign(Employee e, WorkTask task)
    {
        var claimsTask = task.Kind is TaskKind.ReviewClaim or TaskKind.CollectEvidence or TaskKind.IndependentReview or TaskKind.DecideClaim or TaskKind.NotifyAndClose or TaskKind.CustomerReview;
        return claimsTask ? AuthorityRules.Reaches(e.Position, Position.ClaimsManager) : e.Position is Position.FinanceManager or Position.HeadOfFinance;
    }

    public async Task Reassign(int taskId, int toId, string? reason, bool forIndependence)
    {
        var claimId = await desk.Db.Tasks.Where(t => t.Id == taskId).Select(t => (int?)t.ClaimId).FirstOrDefaultAsync() ?? throw Refuse.Missing();
        await desk.Change(claimId, async c =>
        {
            var task = c.Tasks.First(t => t.Id == taskId);
            if (!CanReassign(desk.Me, task)) throw Refuse.Forbidden("Only a manager in this department can reassign the task.");
            if (ClaimRules.Excluded(c, desk.Me)) throw Refuse.Forbidden("You cannot allocate work on this claim because your independence is in question.");
            if (task.Status != WorkTaskStatus.Open) throw Refuse.Conflict("This task is no longer open.");
            await Move(c, task, toId, reason, forIndependence);
            return [];
        });
    }

    /// <summary>Gives an open task to someone else who is allowed to do it. The caller has checked who is asking.</summary>
    public async Task Move(Claim c, WorkTask task, int toId, string? reason, bool forIndependence)
    {
        var why = Text(reason, "the reason", 500);
        // POL-003 §§3.2 and 5.1: replaced for independence means off this claim for good. Leave or workload does not.
        if (forIndependence)
        {
            if (task.AssigneeId is not { } replaced) throw Refuse.Invalid("Nobody has this task, so there is nobody to replace.");
            Exclude(c, replaced, ExclusionReason.ReplacedForIndependence);
        }
        var to = desk.EligibleFor(c, task).FirstOrDefault(e => e.Id == toId) ?? throw Refuse.Invalid("This person is not allowed to do this task.");
        if (to.Id == task.AssigneeId) throw Refuse.Invalid("The task is already with this person.");
        if (desk.IsAway(to, desk.DayOf(task.DueAt))) throw Refuse.Conflict($"{to.Name} is away when this task is due. Choose someone else, or agree a later day first.");
        if (task.Kind is TaskKind.ReviewClaim or TaskKind.CollectEvidence or TaskKind.NotifyAndClose) { c.Officer = to; c.OfficerId = to.Id; }
        else if (forIndependence) await HandOver(c, task.AssigneeId!.Value);
        if (task.Kind == TaskKind.IndependentReview) { var h = c.Holds.First(x => x.Id == task.SubjectId); h.Reviewer = to; h.ReviewerId = to.Id; }
        if (task.Kind == TaskKind.CustomerReview) { var v = c.Reviews.First(x => x.Id == task.SubjectId); v.Reviewer = to; v.ReviewerId = to.Id; }
        task.Assignee = to;
        task.AssigneeId = to.Id;
        task.Chosen = true;
        desk.Log(c.Id, "Task reassigned", $"{task.Title} is now with {to.Name}.", CanBeSeenByFinance(task) ? AuditScope.ClaimsAndFinance : AuditScope.Claims,
            (forIndependence ? "Replaced for independence, and stays off this claim. " : "") + why, CanBeSeenByFinance(task) ? PrivateTo.Finance : PrivateTo.ClaimsManagers);
    }

    public static bool CanBeSeenByFinance(WorkTask t) => t.Kind is TaskKind.PreparePayment or TaskKind.ReleasePayment or TaskKind.ResolveHeldPayment or TaskKind.ConfirmPaymentResult or TaskKind.ReconcilePayments;
}
