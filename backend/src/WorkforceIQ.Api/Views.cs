using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

/// <summary>What each person gets to see. Hidden parts are left out on the server, not just on the screen.</summary>
public class Views(Desk desk, Cover cover, Costs costs, Work work)
{
    static object? Person(Employee? e) => e == null ? null : new { e.Id, e.Name, Position = Words.For(e.Position) };
    static object Can(RuleException? no) => new { Allowed = no == null, Why = no?.Message };

    public static object Me(Employee e) => new { e.Id, e.Name, e.Position, Title = Words.For(e.Position), Department = e.Department.Name, SeesClaims = Access.SeesClaims(e), SeesLedger = LedgerRules.Sees(e.Position), SeesCustomers = CoverRules.SeesCustomers(e.Position), SeesQuotes = CoverRules.SeesQuotes(e.Position), SeesCosts = CostRules.SeesCosts(e.Position), SeesReports = Reports.CanSee(e) };

    public static string Like(string search) => "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    IQueryable<Claim> Visible()
    {
        var me = desk.Me;
        var all = desk.Db.Claims.AsNoTracking();
        if (me.Position == Position.CustomerServiceOfficer || AuthorityRules.IsClaims(me.Position)) return all;
        if (AuthorityRules.IsFinance(me.Position))
            return all.Where(c => c.Proposals.Any(p => p.Kind == ProposalKind.Settlement && p.DecidedAt != null && (p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Superseded)));
        return all.Where(c => false);
    }

    public async Task<object> Claims(string? search, ClaimStatus? status, string? show, int page)
    {
        if (!Access.SeesClaims(desk.Me)) throw Refuse.Forbidden("System access does not include claims.");
        const int size = 20;
        var found = Visible();
        if (status != null) found = found.Where(c => c.Status == status);
        if (!string.IsNullOrEmpty(show)) found = Insights.Pick(found, show, desk);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = Like(search);
            found = found.Where(c => EF.Functions.ILike(c.Reference, like) || EF.Functions.ILike(c.Policy.Customer.Name, like) || EF.Functions.ILike(c.Policy.InsuredItem, like));
        }
        var total = await found.CountAsync();
        page = Math.Clamp(page, 1, Math.Max(1, (total + size - 1) / size));
        var rows = await found.OrderByDescending(c => c.Id).Skip((page - 1) * size).Take(size)
            .Select(c => new { c.Id, c.Reference, Customer = c.Policy.Customer.Name, Address = c.Policy.InsuredItem, c.Status, OnHold = c.Holds.Any(h => h.ClearedAt == null), Officer = c.Officer.Name, c.ReceivedOn })
            .ToListAsync();
        return new { Total = total, Page = page, Pages = Math.Max(1, (total + size - 1) / size), Rows = rows };
    }

    public async Task<object> Policies() => desk.Me.Position == Position.CustomerServiceOfficer || AuthorityRules.IsClaims(desk.Me.Position)
        ? await desk.Db.Policies.AsNoTracking().OrderBy(p => p.Number).Select(p => new { p.Id, p.Number, Customer = p.Customer.Name, p.Product, p.InsuredItem, p.StartsOn, p.EndsOn }).ToListAsync()
        : throw Refuse.Forbidden("Only Customer Service or Claims can look up policies.");

    public async Task<object> Tasks()
    {
        var me = desk.Me;
        var open = await desk.Db.Tasks.AsNoTracking().Include(t => t.Claim).ThenInclude(c => c.Policy).ThenInclude(p => p.Customer).Include(t => t.Assignee)
            .Where(t => t.Status == WorkTaskStatus.Open).OrderBy(t => t.DueAt).ThenBy(t => t.Id).ToListAsync();
        object Row(WorkTask t) => new { t.Id, t.Title, t.DoneWhen, t.DueAt, Late = t.DueAt < desk.Now, t.ClaimId, Claim = t.Claim.Reference, Customer = t.Claim.Policy.Customer.Name, Address = t.Claim.Policy.InsuredItem, Assignee = t.Assignee?.Name };
        return new
        {
            Mine = open.Where(t => t.AssigneeId == me.Id).Select(Row),
            Team = open.Where(t => t.AssigneeId != me.Id && ClaimActions.CanReassign(me, t)).Select(Row),
            Quotes = await cover.ToDecide(), Renewals = await cover.RenewalsDue(1, 5), Fees = await costs.FeesToDecide(), Requests = await work.Waiting(), Overload = await work.MyOverload(),
        };
    }

    public async Task<object> Claim(int id)
    {
        await desk.LoadStaff();
        var c = await desk.Load(id);
        var me = desk.Me;
        if (c == null || !Access.CanOpen(me, c)) throw Refuse.Missing();
        var claims = AuthorityRules.IsClaims(me.Position);
        var finance = AuthorityRules.IsFinance(me.Position);
        var approval = c.CurrentApproval;
        var terms = c.Policy.TermsOn(c.LossDate);

        var scopes = claims ? new[] { AuditScope.Everyone, AuditScope.Claims, AuditScope.ClaimsAndFinance } : finance ? [AuditScope.Everyone, AuditScope.ClaimsAndFinance] : [AuditScope.Everyone];
        var history = await desk.Db.Audit.AsNoTracking().Where(a => a.ClaimId == id && scopes.Contains(a.Scope)).OrderByDescending(a => a.Id)
            .Select(a => new { a.Id, a.At, Who = a.Actor!.Name, a.Action, a.Detail, a.PrivateDetail, a.PrivateTo }).ToListAsync();
        var senior = AuthorityRules.Reaches(me.Position, Position.ClaimsManager) && !ClaimRules.Excluded(c, me);
        bool Reads(PrivateTo to) => to == PrivateTo.Finance && finance || to == PrivateTo.ClaimsManagers && senior;

        // Who could take each open task over, for a manager who may move it.
        var options = new Dictionary<int, Desk.Suggestions>();
        foreach (var t in c.Tasks.Where(t => t.Status == WorkTaskStatus.Open && ClaimActions.CanReassign(me, t) && !ClaimRules.Excluded(c, me))) options[t.Id] = await desk.Suggest(c, t);
        return new
        {
            c.Id, c.Reference, c.Status, OnHold = c.ActiveHolds.Any(), c.ReceivedOn, c.LossDate, Officer = Person(c.Officer), c.FollowUpOn, c.ClosedAt,
            Customer = finance ? new { c.Policy.Customer.Name, Email = "", Phone = "" } : new { c.Policy.Customer.Name, c.Policy.Customer.Email, c.Policy.Customer.Phone },
            Policy = new { c.Policy.Id, c.Policy.Number, c.Policy.Product, c.Policy.InsuredItem, c.Policy.StartsOn, c.Policy.EndsOn, SumInsured = finance ? (decimal?)null : terms.SumInsured, Excess = finance ? (decimal?)null : terms.Excess, Conditions = finance ? "" : terms.Conditions },
            Report = finance ? null : new { c.WhatHappened, c.AffectedAreas, c.Cause, c.WaterDamage, c.ContactChannel, c.ImmediateHelp },
            Evidence = finance ? null : c.Evidence.OrderBy(e => e.Id).Select(e => new { e.Id, e.Name, e.WhyNeeded, e.Status, Note = claims ? e.Note : "",
                NeedsManagerForAlternative = !ClaimActions.OfficerMayAcceptAlternative(e) && !AuthorityRules.Reaches(me.Position, Position.ClaimsManager) }),
            Holds = !claims ? null : c.Holds.OrderBy(h => h.Id).Select(h =>
            {
                var head = AuthorityRules.Reaches(me.Position, Position.HeadOfClaims) && h.ConflictedEmployeeId != me.Id && !ClaimRules.Excluded(c, me);
                var full = h.ReviewerId == me.Id || head;
                return new
                {
                    h.Id, h.RaisedAt, h.ClearedAt, Reviewer = Person(h.Reviewer), Restricted = !full,
                    Reason = full || h.RaisedById == me.Id ? h.Reason : (HoldReason?)null, Details = full || h.RaisedById == me.Id ? h.Details : "",
                    ConflictedPerson = full ? h.ConflictedEmployee?.Name : null, IsConflict = full && h.ConflictedEmployeeId != null, Findings = full ? h.Findings : "",
                    CanClear = Can(ClaimActions.ClearHoldBlock(desk, c, h, me)),
                };
            }),
            Proposals = !claims ? null : c.Proposals.OrderByDescending(p => p.Id).Select(p => new
            {
                p.Id, p.Reference, p.Kind, p.Amount, p.RepairEstimate, p.MayExceedTopBand, p.Reasons, p.AssessmentNote, p.PayeeReference, MinimumLevel = Words.For(p.MinimumLevel), p.Status,
                PreparedBy = Person(p.PreparedBy), p.PreparedAt, DecidedBy = Person(p.DecidedBy), p.DecidedAt, p.DecisionReason, p.DelegationReference,
                Replaces = c.Proposals.FirstOrDefault(x => x.Id == p.ReplacesId)?.Reference,
                CanDecide = p.Id == c.CurrentProposal?.Id ? Can(ClaimRules.DecisionBlock(desk, c, p, me)) : null,
            }),
            Approval = approval == null || !claims && !finance ? null : new
            {
                approval.Reference, approval.Amount, approval.PayeeReference, DecidedBy = Person(approval.DecidedBy), approval.DecidedAt,
                Available = AuthorityRules.Available(approval.Amount!.Value, c.Payments), Paid = c.Payments.Where(p => p.Status == PaymentStatus.Paid).Sum(p => p.Amount),
                Committed = c.Payments.Where(p => p.IsCommitted).Sum(p => p.Amount),
            },
            Payments = !claims && !finance ? null : c.Payments.OrderBy(p => p.Id).Select(p => new
            {
                p.Id, p.Reference, p.Amount, p.PayeeReference, p.Status, HoldReason = finance ? PaymentRules.HoldReason(c, p) : "", p.Escalated, EscalationReason = finance ? p.EscalationReason : "", p.PayeeDetailsChanged, Verified = p.PayeeVerification != "",
                PreparedBy = Person(p.PreparedBy), p.PreparedAt, ReleasedBy = Person(p.ReleasedBy), p.ReleasedAt, ReleaseReason = finance ? p.ReleaseReason : "", DelegationReference = finance ? p.DelegationReference : "",
                ResultNote = finance ? p.ResultNote : "", Replaces = c.Payments.FirstOrDefault(x => x.Id == p.ReplacesId)?.Reference,
                NeedsReplacement = p.Status == PaymentStatus.Failed && !c.Payments.Any(x => x.ReplacesId == p.Id && x.Status != PaymentStatus.Cancelled),
                NeedsResolving = PaymentRules.NeedsResolving(p, approval),
                CanRelease = Can(PaymentRules.ReleaseBlock(desk, c, p, me)), CanEscalate = Can(PaymentActions.EscalateBlock(c, p, me)),
                CanResolve = Can(PaymentRules.ResolveBlock(c, p, me)), CanCancel = Can(PaymentActions.CancelBlock(c, p, me)), CanRecordResult = Can(PaymentRules.ResultBlock(c, p, me)),
            }),
            Reviews = finance ? null : c.Reviews.OrderBy(r => r.Id).Select(r => new
            {
                r.Id, r.Grounds, r.RecordedAt, Reviewer = Person(r.Reviewer), r.Outcome, Reasons = claims ? r.Reasons : "", r.CompletedAt,
                CanComplete = Can(r.CompletedAt != null ? Refuse.Conflict("Complete.") : r.ReviewerId != me.Id ? Refuse.Forbidden("Only the assigned reviewer.") : ClaimRules.CustomerReviewerBlock(desk, c, me)),
            }),
            Tasks = c.Tasks.Where(t => claims || finance && !ClaimActionsOnly(t) || t.AssigneeId == me.Id).OrderBy(t => t.Id).Select(t => new
            {
                t.Id, t.Title, t.DoneWhen, t.Status, t.DueAt, Late = t.Status == WorkTaskStatus.Open && t.DueAt < desk.Now, Assignee = Person(t.Assignee), Mine = t.AssigneeId == me.Id,
                Options = t.Status == WorkTaskStatus.Open && ClaimActions.CanReassign(me, t) && !ClaimRules.Excluded(c, me) ? options[t.Id] : null, t.Chosen,
            }),
            Costs = await costs.ForClaim(c),
            // People who can be named in a conflict of interest.
            ClaimsPeople = claims ? desk.Staff.Where(e => AuthorityRules.IsClaims(e.Position)).Select(Person) : [],
            Can = new
            {
                HandleEvidence = Can(ClaimRules.HandlerBlock(c, me, ClaimStatus.Review, ClaimStatus.AwaitingEvidence)),
                Propose = Can(ClaimRules.ProposeBlock(c, me)), RaiseHold = Can(ClaimActions.RaiseHoldBlock(c, me)), Revise = Can(ClaimActions.ReviseBlock(c, me)),
                RequestReview = Can(ClaimActions.RequestReviewBlock(c, me)), Close = Can(ClaimActions.CloseBlock(c, me)),
                PreparePayment = Can(PaymentRules.PrepareBlock(c, me)), Reconcile = Can(PaymentRules.ReconcileBlock(c, me)), DeclareInterest = Can(PaymentActions.InterestBlock(c, me)),
            },
            History = history.Select(h => new { h.Id, h.At, h.Who, h.Action, Detail = Reads(h.PrivateTo) && h.PrivateDetail != "" ? $"{h.Detail} {h.PrivateDetail}" : h.Detail }),
        };
    }

    static bool ClaimActionsOnly(WorkTask t) => t.Kind is TaskKind.ReviewClaim or TaskKind.CollectEvidence or TaskKind.IndependentReview or TaskKind.DecideClaim or TaskKind.NotifyAndClose or TaskKind.CustomerReview;
}
