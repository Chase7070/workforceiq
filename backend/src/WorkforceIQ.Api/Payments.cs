namespace WorkforceIQ.Api;

public record NewPayment(Guid RequestId, decimal Amount, bool PayeeDetailsChanged, int? ReplacesId = null, string? CauseResolved = null);
public record PaymentResult(PaymentStatus Status, string Note);

public static class PaymentRules
{
    /// <summary>A held payment that Finance has to sort out before anyone can release it.</summary>
    public static bool NeedsResolving(Payment p, Proposal? approval) =>
        p.Status == PaymentStatus.OnHold && (!p.Escalated || p.ProposalId != approval?.Id || p.PayeeDetailsChanged && p.PayeeVerification == "");

    /// <summary>An independent Finance Manager looks first, even when only the Head of Finance may release.</summary>
    static bool ManagerCanCheck(Desk desk, Claim c, Payment p, decimal total) => desk.Staff.Any(e => e.Position == Position.FinanceManager && e.Id != p.PreparedById && !ClaimRules.Excluded(c, e)
        && (total > AuthorityRules.ReleaseCeiling || AuthorityRules.Current(e.Delegations, DelegationKind.PaymentRelease, total, desk.Today) != null));

    /// <summary>Who gets the checking task: whoever can release, or for a high total the manager who checks it and refers it on.</summary>
    public static RuleException? CheckerBlock(Desk desk, Claim c, Payment p, Employee e)
    {
        var refer = c.CurrentApproval is { } a && (a.Amount > AuthorityRules.ReleaseCeiling || p.EscalationReason != "") && !p.Escalated && e.Position == Position.FinanceManager && e.Id != p.PreparedById;
        return refer ? PaymentActions.EscalateBlock(c, p, e) : ReleaseBlock(desk, c, p, e);
    }

    /// <summary>POL-004 §3.1 and POL-008 §§2.1–3.1.</summary>
    public static RuleException? ReleaseBlock(Desk desk, Claim c, Payment p, Employee e)
    {
        if (e.Position is not (Position.FinanceManager or Position.HeadOfFinance)) return Refuse.Forbidden("Only a Finance Manager or the Head of Finance can release a payment.");
        if (ApprovalBlock(c) is { } no) return no;
        var approval = c.CurrentApproval!;
        if (p.ProposalId != approval.Id) return Refuse.Conflict("The approval changed after this payment was prepared. It must be checked against the new one first.");
        if (p.Status != PaymentStatus.PendingReview && p is not { Status: PaymentStatus.OnHold, Escalated: true }) return Refuse.Conflict("This payment is not waiting for release.");
        if (p.PayeeDetailsChanged && p.PayeeVerification == "") return Refuse.Conflict("The changed payment details have not been confirmed independently.");
        if (AuthorityRules.Available(approval.Amount!.Value, c.Payments) < 0) return Refuse.Conflict("Payments already exceed the approved total. Finance and Claims must reconcile this first.");
        if (p.PreparedById == e.Id) return Refuse.Forbidden("You prepared this payment, so someone else must release it.");
        if (ClaimRules.Excluded(c, e)) return Refuse.Forbidden("You have an interest in this claim, so someone else must release it.");
        if (AuthorityRules.MinimumForRelease(approval.Amount.Value, p.Escalated) == Position.HeadOfFinance && e.Position != Position.HeadOfFinance)
            return Refuse.Forbidden(p.Escalated ? "This payment was sent to the Head of Finance." : $"The approved total is above {Words.Money(AuthorityRules.ReleaseCeiling)}, so the Head of Finance must decide. Check it and send it on.");
        if (e.Position == Position.FinanceManager && p.EscalationReason != "") return Refuse.Forbidden("The payment this replaces was with the Head of Finance, so the Head of Finance must decide. Check this one and send it on.");
        if (e.Position == Position.HeadOfFinance && !p.Escalated && ManagerCanCheck(desk, c, p, approval.Amount.Value))
            return Refuse.Conflict("A Finance Manager checks this first and sends it to you if needed.");
        if (AuthorityRules.Current(e.Delegations, DelegationKind.PaymentRelease, approval.Amount.Value, desk.Today) == null)
            return Refuse.Forbidden("Your current written delegation does not cover the approved total.");
        return null;
    }

    static RuleException? ApprovalBlock(Claim c)
    {
        if (c.ActiveHolds.Any()) return Refuse.Conflict("The claim is on hold, so no payment can move.");
        return c.Status != ClaimStatus.Approved || c.CurrentApproval == null ? Refuse.Conflict("There is no current approval to pay against.") : null;
    }

    /// <summary>Preparing, resolving and reconciling. A manager may prepare, but then cannot release the same payment.</summary>
    public static RuleException? PrepareBlock(Claim c, Employee e)
    {
        if (e.Position is not (Position.FinanceOfficer or Position.FinanceManager)) return Refuse.Forbidden("Only Finance can prepare a payment.");
        return ClaimRules.Excluded(c, e) ? Refuse.Forbidden("You have an interest in this claim, so someone else must handle it.") : ApprovalBlock(c);
    }

    public static RuleException? ResolveBlock(Claim c, Payment p, Employee e)
    {
        if (!AuthorityRules.IsFinance(e.Position)) return Refuse.Forbidden("Only Finance can resolve a held payment.");
        if (ApprovalBlock(c) is { } no) return no;
        if (!NeedsResolving(p, c.CurrentApproval)) return Refuse.Conflict("This payment is not waiting for Finance to resolve a hold.");
        if (MustCancel(c, p) is { } cancel) return cancel;
        return e.Position == Position.HeadOfFinance ? Refuse.Forbidden("A Finance Officer checks it against the new approval first. Then it comes back to you.") : PrepareBlock(c, e);
    }

    /// <summary>What stops a held payment now. Once a new total is approved, "being revised" is no longer true.</summary>
    public static string HoldReason(Claim c, Payment p) =>
        p.Status != PaymentStatus.OnHold ? "" : c.CurrentApproval is not { } a || p.ProposalId == a.Id ? p.HoldReason
        : MustCancel(c, p)?.Message ?? "A new total is approved. Finance must check this payment against it before it can be released.";

    /// <summary>A held payment that no longer fits the approval cannot be resolved, only cancelled.</summary>
    static RuleException? MustCancel(Claim c, Payment p) =>
        c.CurrentApproval!.PayeeReference != p.PayeeReference ? Refuse.Conflict("The payee changed with the new approval. Cancel this payment and prepare a new one.")
        : AuthorityRules.Available(c.CurrentApproval.Amount!.Value, c.Payments) < 0 ? Refuse.Conflict("Paid and open payments exceed the new approved total. Cancel this payment and prepare the right amount.") : null;

    /// <summary>Who can move a held payment on: whoever can resolve it or, when it has to be cancelled, whoever may cancel it.</summary>
    public static RuleException? HeldPaymentBlock(Claim c, Payment p, Employee e) =>
        MustCancel(c, p) != null ? PaymentActions.CancelBlock(c, p, e) : ResolveBlock(c, p, e);

    /// <summary>A result is a fact about money already sent, so it can be recorded even while the claim is held or being revised.</summary>
    public static RuleException? ResultBlock(Claim c, Payment p, Employee e)
    {
        if (e.Position is not (Position.FinanceOfficer or Position.FinanceManager)) return Refuse.Forbidden("Only Finance can record a payment result.");
        if (ClaimRules.Excluded(c, e)) return Refuse.Forbidden("You have an interest in this claim, so someone else must handle it.");
        return p.Status is PaymentStatus.Released or PaymentStatus.Unknown ? null : Refuse.Conflict("This payment is not waiting for a result.");
    }

    public static RuleException? ReconcileBlock(Claim c, Employee e)
    {
        if (PrepareBlock(c, e) is { } no) return no;
        if (c.Payments.Any(p => p.IsCommitted)) return Refuse.Conflict("A payment is still open.");
        var left = AuthorityRules.Available(c.CurrentApproval!.Amount!.Value, c.Payments);
        if (left > 0) return Refuse.Conflict($"{Words.Money(left)} of the approved total is still unpaid.");
        return left < 0 ? Refuse.Conflict($"Payments exceed the approved total by {Words.Money(-left)}. Finance and Claims must resolve this. Nothing is recovered automatically.") : null;
    }
}

public class PaymentActions(Desk desk)
{
    static void Check(RuleException? refusal) { if (refusal != null) throw refusal; }
    static Payment Find(Claim c, int id) => c.Payments.FirstOrDefault(p => p.Id == id) ?? throw Refuse.Missing();

    public Task Prepare(int claimId, NewPayment r) => desk.Change(claimId, async c =>
    {
        if (r.RequestId == Guid.Empty) throw Refuse.Invalid("The request has no identifier. Reload the page and try again.");
        // A repeated request returns quietly instead of making a second payment.
        if (c.Payments.Any(p => p.RequestId == r.RequestId)) return [];
        Check(PaymentRules.PrepareBlock(c, desk.Me));
        var approval = c.CurrentApproval!;
        AuthorityRules.CheckAmount(r.Amount);
        var available = AuthorityRules.Available(approval.Amount!.Value, c.Payments);
        if (r.Amount > available) throw Refuse.Conflict($"Only {Words.Money(Math.Max(0, available))} is still available after paid and open payments.");
        string note = "", cause = "";
        if (r.ReplacesId is { } failedId)
        {
            var failed = Find(c, failedId);
            if (failed.Status != PaymentStatus.Failed) throw Refuse.Conflict("Only a confirmed failure can be replaced.");
            if (c.Payments.Any(p => p.ReplacesId == failedId && p.Status != PaymentStatus.Cancelled)) throw Refuse.Conflict("This failed payment already has a replacement.");
            note = $" Replaces {failed.Reference}.";
            cause = ClaimActions.Text(r.CauseResolved, "how the cause of the failure was resolved", 500);
        }
        else if (c.Payments.Any(f => f.Status == PaymentStatus.Failed && !c.Payments.Any(p => p.ReplacesId == f.Id && p.Status != PaymentStatus.Cancelled)))
            throw Refuse.Invalid("A failed payment has no replacement yet. Link this payment to it.");

        // Cancelling does not answer the question that sent a payment to the Head of Finance. A manager checks the new one, then it goes back there.
        var unresolved = c.Payments.LastOrDefault(p => p is { Escalated: true, Status: PaymentStatus.Cancelled });
        if (unresolved != null && c.Payments.Any(p => p.Id > unresolved.Id && p is { Escalated: true, ReleasedAt: not null })) unresolved = null;
        var payment = new Payment
        {
            ClaimId = c.Id, RequestId = r.RequestId, ProposalId = approval.Id, Amount = r.Amount, PayeeReference = approval.PayeeReference, PayeeDetailsChanged = r.PayeeDetailsChanged,
            EscalationReason = unresolved == null ? "" : $"Carried over from {unresolved.Reference}: {unresolved.EscalationReason}",
            Status = r.PayeeDetailsChanged ? PaymentStatus.OnHold : PaymentStatus.PendingReview, HoldReason = r.PayeeDetailsChanged ? "Payment details changed. Independent confirmation is needed." : "",
            PreparedBy = desk.Me, PreparedById = desk.Me.Id, PreparedAt = desk.Now, ReplacesId = r.ReplacesId, Reference = await desk.Db.NextReference("PAY", "payment_number", desk.Today.Year),
        };
        c.Payments.Add(payment);
        desk.Log(c.Id, "Payment prepared", $"{payment.Reference}. {Words.Money(r.Amount)} to {payment.PayeeReference}.{note}", AuditScope.ClaimsAndFinance, cause, PrivateTo.Finance);
        return [TaskKind.PreparePayment];
    });

    /// <summary>Puts a held payment back in line for release: checks the payee, and the latest approval if it was revised.</summary>
    public Task Resolve(int claimId, int paymentId, Reason r) => desk.Change(claimId, c =>
    {
        var p = Find(c, paymentId);
        Check(PaymentRules.ResolveBlock(c, p, desk.Me));
        var approval = c.CurrentApproval!;
        var note = ClaimActions.Text(r.Text, p.PayeeDetailsChanged && p.PayeeVerification == "" ? "the reference of the check made through a contact you already trusted" : "what you checked", 500);
        if (p.PayeeDetailsChanged && p.PayeeVerification == "") p.PayeeVerification = note;
        p.ProposalId = approval.Id;
        p.HoldReason = "";
        p.Status = p.Escalated ? PaymentStatus.OnHold : PaymentStatus.PendingReview;
        desk.Log(c.Id, "Payment hold resolved", $"{p.Reference} is ready for the next check.", AuditScope.ClaimsAndFinance, note, PrivateTo.Finance);
        return [TaskKind.ResolveHeldPayment];
    });

    public static RuleException? CancelBlock(Claim c, Payment p, Employee e)
    {
        if (e.Position is not (Position.FinanceOfficer or Position.FinanceManager or Position.HeadOfFinance)) return Refuse.Forbidden("Only Finance can cancel a payment.");
        if (ClaimRules.Excluded(c, e)) return Refuse.Forbidden("You have an interest in this claim, so someone else must handle it.");
        if (p.Escalated && e.Position != Position.HeadOfFinance) return Refuse.Forbidden("This payment is with the Head of Finance, who is the only one who can cancel it.");
        return p.Status is PaymentStatus.PendingReview or PaymentStatus.OnHold ? null : Refuse.Conflict("Only a payment that was never released can be cancelled.");
    }

    public Task Cancel(int claimId, int paymentId, Reason r) => desk.Change(claimId, c =>
    {
        var p = Find(c, paymentId);
        Check(CancelBlock(c, p, desk.Me));
        p.ResultNote = ClaimActions.Text(r.Text, "the reason", 500);
        p.Status = PaymentStatus.Cancelled;
        desk.Log(c.Id, "Payment cancelled", $"{p.Reference}. It was never released.", AuditScope.ClaimsAndFinance, p.ResultNote, PrivateTo.Finance);
        return [];
    });

    public Task Release(int claimId, int paymentId, Reason r) => desk.Change(claimId, c =>
    {
        var p = Find(c, paymentId);
        Check(PaymentRules.ReleaseBlock(desk, c, p, desk.Me));
        p.ReleaseReason = ClaimActions.Text(r.Text, "what you checked", 1000);
        p.Status = PaymentStatus.Released;
        p.ReleasedBy = desk.Me;
        p.ReleasedById = desk.Me.Id;
        p.ReleasedAt = desk.Now;
        p.HoldReason = "";
        p.DelegationReference = AuthorityRules.Current(desk.Me.Delegations, DelegationKind.PaymentRelease, c.CurrentApproval!.Amount!.Value, desk.Today)!.Reference;
        desk.Log(c.Id, "Payment released", $"{p.Reference}. {Words.Money(p.Amount)}. Simulated, no money moves.", AuditScope.ClaimsAndFinance);
        return [TaskKind.ReleasePayment];
    });

    public static RuleException? EscalateBlock(Claim c, Payment p, Employee e)
    {
        if (e.Position != Position.FinanceManager) return Refuse.Forbidden("Only a Finance Manager can send a payment to the Head of Finance.");
        if (ClaimRules.Excluded(c, e)) return Refuse.Forbidden("You have an interest in this claim, so someone else must handle it.");
        return p.Status == PaymentStatus.PendingReview ? null : Refuse.Conflict("This payment is not waiting for release.");
    }

    public Task Escalate(int claimId, int paymentId, Reason r) => desk.Change(claimId, c =>
    {
        var p = Find(c, paymentId);
        Check(EscalateBlock(c, p, desk.Me));
        var why = ClaimActions.Text(r.Text, "the reason", 500);
        p.EscalationReason = p.EscalationReason == "" ? why : $"{why} {p.EscalationReason}";
        p.Status = PaymentStatus.OnHold;
        p.Escalated = true;
        desk.Log(c.Id, "Payment held", $"{p.Reference} is with the Head of Finance.", AuditScope.ClaimsAndFinance, p.EscalationReason, PrivateTo.Finance);
        return [];
    });

    public Task Result(int claimId, int paymentId, PaymentResult r) => desk.Change(claimId, c =>
    {
        var p = Find(c, paymentId);
        Check(PaymentRules.ResultBlock(c, p, desk.Me));
        if (r.Status is not (PaymentStatus.Paid or PaymentStatus.Failed or PaymentStatus.Unknown)) throw Refuse.Invalid("Choose paid, failed or unknown.");
        if (r.Status == p.Status) throw Refuse.Conflict("The result is already recorded as unknown.");
        p.ResultNote = ClaimActions.Text(r.Note, "what confirms this result", 500);
        p.Status = r.Status;
        p.ResultAt = desk.Now;
        desk.Log(c.Id, r.Status switch { PaymentStatus.Paid => "Payment confirmed", PaymentStatus.Failed => "Payment failed", _ => "Payment result unknown" },
            $"{p.Reference}. {(r.Status == PaymentStatus.Unknown ? "The money stays committed. Do not send it again." : Words.Money(p.Amount))}", AuditScope.ClaimsAndFinance, p.ResultNote, PrivateTo.Finance);
        return r.Status == PaymentStatus.Unknown ? [] : [TaskKind.ConfirmPaymentResult];
    });

    public Task Reconcile(int claimId, Reason r) => desk.Change(claimId, c =>
    {
        Check(PaymentRules.ReconcileBlock(c, desk.Me));
        var note = ClaimActions.Text(r.Text, "what you compared", 500);
        c.Status = ClaimStatus.Reconciled;
        desk.Log(c.Id, "Payments reconciled", $"Paid in full against {c.CurrentApproval!.Reference}.", AuditScope.ClaimsAndFinance, note, PrivateTo.Finance);
        return [TaskKind.ReconcilePayments];
    });

    public static RuleException? InterestBlock(Claim c, Employee e) => !AuthorityRules.IsFinance(e.Position) ? Refuse.Forbidden("Claims staff use a hold instead.")
        : ClaimRules.Excluded(c, e) ? Refuse.Conflict("Your interest is already recorded.") : c.Status == ClaimStatus.Closed ? Refuse.Conflict("The claim is closed.") : null;

    public Task DeclareInterest(int claimId) => desk.Change(claimId, c =>
    {
        Check(InterestBlock(c, desk.Me));
        c.Exclusions.Add(new() { ClaimId = c.Id, EmployeeId = desk.Me.Id, Reason = ExclusionReason.ConflictConfirmed });
        desk.Log(c.Id, "Finance reassigned", "One Finance person stepped back from this claim.", AuditScope.ClaimsAndFinance);
        return [];
    });
}
