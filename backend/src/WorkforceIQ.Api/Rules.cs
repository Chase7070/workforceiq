namespace WorkforceIQ.Api;

/// <summary>A refusal the person can read. Status is the HTTP code.</summary>
public class RuleException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public static class Refuse
{
    public static RuleException Invalid(string message) => new(422, message);
    public static RuleException Conflict(string message) => new(409, message);
    public static RuleException Forbidden(string message) => new(403, message);
    public static RuleException Missing() => new(404, "Not found, or you do not have access to it.");
}

/// <summary>Amount and authority rules, taken from POL-003 v1.2 and POL-008 v1.1. No database, no model.</summary>
public static class AuthorityRules
{
    public const decimal ReleaseCeiling = 20_000m;
    public const decimal TopBand = 100_000m;

    // POL-003 §4.2. Lower bound excluded, upper bound included.
    static readonly (decimal UpTo, Position Level)[] Bands =
        [(5_000m, Position.ClaimsOfficer), (25_000m, Position.ClaimsManager), (TopBand, Position.HeadOfClaims)];

    static readonly Position[] ClaimsLadder = [Position.ClaimsOfficer, Position.ClaimsManager, Position.HeadOfClaims, Position.ExecutiveApprover];

    public static decimal CheckAmount(decimal amount, bool allowZero = false)
    {
        if (amount < 0 || (amount == 0 && !allowZero)) throw Refuse.Invalid("Enter an amount greater than zero.");
        if (decimal.Round(amount, 2) != amount) throw Refuse.Invalid("Use at most two decimal places. Amounts are never rounded to fit a limit.");
        if (amount >= 1_000_000_000m) throw Refuse.Invalid("That amount is too large.");
        return amount;
    }

    public static Position MinimumForSettlement(decimal total)
    {
        CheckAmount(total);
        foreach (var (upTo, level) in Bands) if (total <= upTo) return level;
        return Position.ExecutiveApprover;
    }

    /// <summary>POL-003 §4.4. Null means no reasonable estimate exists yet.</summary>
    public static Position MinimumForDecline(decimal? assessed, bool mayExceedTopBand)
    {
        if (mayExceedTopBand) return Position.ExecutiveApprover;
        if (assessed is null) return Position.HeadOfClaims;
        CheckAmount(assessed.Value, allowZero: true);
        if (assessed == 0) return Position.ClaimsManager;
        var level = MinimumForSettlement(assessed.Value);
        return Rank(level) < Rank(Position.ClaimsManager) ? Position.ClaimsManager : level;
    }

    public static int Rank(Position position) => Array.IndexOf(ClaimsLadder, position);
    public static bool IsClaims(Position position) => Rank(position) >= 0;
    public static bool IsFinance(Position position) => position is Position.FinanceOfficer or Position.FinanceManager or Position.HeadOfFinance;
    public static bool Reaches(Position position, Position minimum) => IsClaims(position) && Rank(position) >= Rank(minimum);

    public static Delegation? Current(IEnumerable<Delegation> delegations, DelegationKind kind, decimal total, DateOnly today) =>
        delegations.Where(d => d.Kind == kind && d.ValidFrom <= today && (d.ValidUntil == null || today < d.ValidUntil) && (d.Limit == null || total <= d.Limit))
            .OrderBy(d => d.Limit ?? decimal.MaxValue).FirstOrDefault();

    /// <summary>POL-008 §2.1. The whole approved total picks the route, never the instalment.</summary>
    public static Position MinimumForRelease(decimal approvedTotal, bool escalated) =>
        escalated || approvedTotal > ReleaseCeiling ? Position.HeadOfFinance : Position.FinanceManager;

    /// <summary>POL-004 §2.1. Each payment counts once, whether paid or still committed.</summary>
    public static decimal Available(decimal approved, IEnumerable<Payment> payments) =>
        approved - payments.Where(p => p.Status == PaymentStatus.Paid || p.IsCommitted).Sum(p => p.Amount);
}

public static class Words
{
    public static string For(Position p) => p switch
    {
        Position.CustomerServiceOfficer => "Customer Service Officer",
        Position.ClaimsOfficer => "Claims Officer",
        Position.ClaimsManager => "Claims Manager",
        Position.HeadOfClaims => "Head of Claims",
        Position.ExecutiveApprover => "Executive Approver",
        Position.FinanceOfficer => "Finance Officer",
        Position.FinanceManager => "Finance Manager",
        Position.HeadOfFinance => "Head of Finance",
        Position.Underwriter => "Underwriter",
        Position.HeadOfUnderwriting => "Head of Underwriting",
        _ => "System Administrator",
    };

    public static string Money(decimal amount) => "NZ$" + amount.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture);
}
