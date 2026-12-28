namespace WorkforceIQ.Api;

public enum QuoteKind { New, Change, Renewal }
public enum QuoteStatus { Referred, Ready, Declined, Accepted, Withdrawn }
public enum Construction { Timber, Brick, Concrete, Other }
public enum FloodRisk { None, Some, High, Unknown }
public enum Occupancy { Owner, Tenant, Empty }

/// <summary>What a policy covers from a certain day. A change adds a version, so an old loss is always judged on the cover it had.</summary>
public enum Product { House, Contents, Car }

public class PolicyVersion
{
    public int Id { get; set; }
    public int PolicyId { get; set; }
    public int Number { get; set; }
    public DateOnly From { get; set; }
    public decimal SumInsured { get; set; }
    public decimal Excess { get; set; }
    public decimal Premium { get; set; }
    public string Conditions { get; set; } = "";
    public int? QuoteId { get; set; }
}

public class QuoteLine { public string Label { get; set; } = ""; public decimal Amount { get; set; } }

public class Quote
{
    public int Id { get; set; }
    public string Reference { get; set; } = "";
    public Guid RequestId { get; set; }
    public QuoteKind Kind { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    /// <summary>The policy to change or renew, and after acceptance the policy that was issued.</summary>
    public int? PolicyId { get; set; }
    public InsurancePolicy? Policy { get; set; }
    /// <summary>The version this quote was worked out from. If the policy changed since, the quote no longer fits.</summary>
    public int? BasedOnVersion { get; set; }
    public Product Product { get; set; }
    public string InsuredItem { get; set; } = "";
    /// <summary>For a car, the year it was made. Zero for contents, where it does not matter.</summary>
    public int YearBuilt { get; set; }
    public Construction Construction { get; set; }
    public FloodRisk FloodRisk { get; set; }
    public Occupancy Occupancy { get; set; }
    public int? YoungestDriver { get; set; }
    public bool BusinessUse { get; set; }
    public bool ParkedOnStreet { get; set; }
    public bool Modified { get; set; }
    public bool Alarm { get; set; }
    public int DeclaredClaims { get; set; }
    public int KnownClaims { get; set; }
    public decimal SumInsured { get; set; }
    public decimal Excess { get; set; }
    public DateOnly StartsOn { get; set; }
    public DateOnly EndsOn { get; set; }
    public decimal Premium { get; set; }
    /// <summary>Kept with the quote, so a later change of rates never alters it.</summary>
    public List<QuoteLine> Lines { get; set; } = [];
    public decimal? Adjustment { get; set; }
    public decimal Loading { get; set; }
    public string Conditions { get; set; } = "";
    public List<string> ReferralReasons { get; set; } = [];
    public QuoteStatus Status { get; set; }
    public int PreparedById { get; set; }
    public Employee PreparedBy { get; set; } = null!;
    public DateTimeOffset PreparedAt { get; set; }
    public int? DecidedById { get; set; }
    public Employee? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string DecisionReason { get; set; } = "";
    public string DelegationReference { get; set; } = "";
    public DateOnly? ValidUntil { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public string ClosingNote { get; set; } = "";
}

/// <summary>Demo rates and referral rules. No policy document defines them, so every number here is invented and easy to change.</summary>
public static class CoverRules
{
    public const int ValidDays = 30, RenewalWindowDays = 60;

    /// <summary>What can be insured, and up to what amount without asking an underwriter.</summary>
    public record Range(decimal Lowest, decimal Highest, decimal Automatic, string Prefix);
    public static readonly Dictionary<Product, Range> Ranges = new()
    {
        [Product.House] = new(100_000m, 5_000_000m, 1_000_000m, "HSE"),
        [Product.Contents] = new(5_000m, 500_000m, 150_000m, "CON"),
        [Product.Car] = new(1_000m, 200_000m, 80_000m, "CAR"),
    };
    public static readonly decimal[] Excesses = [500m, 750m, 1_000m, 2_000m, 5_000m];

    public static bool IsUnderwriting(Position p) => p is Position.Underwriter or Position.HeadOfUnderwriting;
    public static bool SeesCustomers(Position p) => p == Position.CustomerServiceOfficer || IsUnderwriting(p) || AuthorityRules.IsClaims(p);
    public static bool SeesQuotes(Position p) => p == Position.CustomerServiceOfficer || IsUnderwriting(p);

    public static (decimal Total, List<QuoteLine> Lines) Price(Quote q, int year)
    {
        var basis = q.Product switch { Product.Car => 250m + q.SumInsured * 0.028m, Product.Contents => 150m + q.SumInsured * 0.0045m, _ => 300m + q.SumInsured * 0.0012m };
        var lines = new List<QuoteLine> { new() { Label = "Standard price for this sum insured", Amount = Cents(basis) } };
        void Add(string label, decimal percent) { if (percent != 0) lines.Add(new() { Label = $"{label} ({percent:+0.##;-0.##}%)", Amount = Cents(basis * percent / 100) }); }
        if (q.Product == Product.Car)
        {
            Add("Youngest driver", q.YoungestDriver switch { < 21 => 60, < 25 => 40, _ => 0 });
            Add("Car is more than 15 years old", year - q.YearBuilt > 15 ? 10 : 0);
            Add("Used for work", q.BusinessUse ? 15 : 0);
            Add("Parked on the street at night", q.ParkedOnStreet ? 8 : 0);
        }
        else
        {
            if (q.Product == Product.House)
            {
                Add("House is more than 50 years old", year - q.YearBuilt > 50 ? 15 : 0);
                Add("Unusual construction", q.Construction == Construction.Other ? 10 : 0);
            }
            Add("Flood risk", q.FloodRisk switch { FloodRisk.Some => 20, FloodRisk.High => 50, _ => 0 });
            Add("How the house is used", q.Occupancy switch { Occupancy.Tenant => 10, Occupancy.Empty => 40, _ => 0 });
            Add("Monitored alarm", q.Alarm ? -5 : 0);
        }
        Add("Earlier claims", Claims(q) switch { 0 => 0, 1 => 10, 2 => 20, _ => 40 });
        Add("Chosen excess", q.Excess switch { >= 5_000 => -20, >= 2_000 => -10, >= 1_000 => -5, _ => 0 });
        Add("Added by the underwriter", q.Loading);
        return (lines.Sum(l => l.Amount), lines);
    }

    /// <summary>The higher of what the customer said and what this system knows.</summary>
    public static int Claims(Quote q) => Math.Max(q.DeclaredClaims, q.KnownClaims);

    /// <summary>Anything listed here needs a person. An empty list means the standard terms can be offered at once.</summary>
    public static List<string> ReferralReasons(Quote q, decimal? currentSum)
    {
        var reasons = new List<string>();
        if (q.SumInsured > Ranges[q.Product].Automatic) reasons.Add($"The sum insured is above {Words.Money(Ranges[q.Product].Automatic)}.");
        if (q.Product == Product.Car)
        {
            if (q.YoungestDriver < 21) reasons.Add("The youngest driver is under 21.");
            if (q.Modified) reasons.Add("The car was modified.");
        }
        else
        {
            if (q.Product == Product.House && q.YearBuilt < 1940) reasons.Add("The house was built before 1940.");
            if (q.Product == Product.House && q.Construction == Construction.Other) reasons.Add("The construction is unusual.");
            if (q.FloodRisk is FloodRisk.High) reasons.Add("The flood risk is high.");
            if (q.FloodRisk is FloodRisk.Unknown) reasons.Add("The flood risk is not known.");
            if (q.Occupancy == Occupancy.Empty) reasons.Add("The house is empty.");
        }
        if (Claims(q) >= 3) reasons.Add($"There were {Claims(q)} claims in the last five years.");
        if (q.KnownClaims > q.DeclaredClaims) reasons.Add($"The customer mentioned {q.DeclaredClaims} earlier claims, but our records show {q.KnownClaims}.");
        if (currentSum is { } sum && q.SumInsured > sum * 1.2m) reasons.Add("The sum insured goes up by more than 20%.");
        return reasons;
    }

    /// <summary>A change part way through the year only costs its share of the days left. Negative means the price goes down.</summary>
    public static decimal Share(decimal yearly, DateOnly from, DateOnly startsOn, DateOnly endsOn) =>
        Cents(yearly * (endsOn.DayNumber - from.DayNumber) / Math.Max(1, endsOn.DayNumber - startsOn.DayNumber));

    /// <summary>So "14 Kowhai Lane, Mount Eden" and "14 kowhai lane  Mount Eden" count as one house.</summary>
    public static string SameHouse(string address) => string.Join(' ', new string(address.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c == '/' ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));


    /// <summary>What makes two quotes about the same thing: the kind of cover with the address, or the number plate of the car.</summary>
    public static string Same(Product product, string item) => $"{product}:{SameHouse(product == Product.Car ? item[(item.LastIndexOf(',') + 1)..] : item)}";

    public static string Word(Product p) => p switch { Product.Car => "car", Product.Contents => "home contents", _ => "house" };

    static decimal Cents(decimal n) => Math.Round(n, 2, MidpointRounding.AwayFromZero);
}
