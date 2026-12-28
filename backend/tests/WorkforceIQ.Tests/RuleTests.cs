using WorkforceIQ.Api;

namespace WorkforceIQ.Tests;

/// <summary>POL-003 v1.2 §§4.2 and 4.4, POL-004 v1.1 §2.1, POL-008 v1.1 §2.1.</summary>
public class RuleTests
{
    [Theory]
    [InlineData("0.01", Position.ClaimsOfficer)]
    [InlineData("4999.00", Position.ClaimsOfficer)]
    [InlineData("5000.00", Position.ClaimsOfficer)]
    [InlineData("5000.01", Position.ClaimsManager)]
    [InlineData("15000.00", Position.ClaimsManager)]
    [InlineData("25000.00", Position.ClaimsManager)]
    [InlineData("25000.01", Position.HeadOfClaims)]
    [InlineData("100000.00", Position.HeadOfClaims)]
    [InlineData("100000.01", Position.ExecutiveApprover)]
    public void Settlement_bands_include_their_upper_bound(string amount, Position expected) =>
        Assert.Equal(expected, AuthorityRules.MinimumForSettlement(decimal.Parse(amount)));

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("5000.001")]
    public void Settlement_amounts_are_never_rounded_or_guessed(string amount) =>
        Assert.Throws<RuleException>(() => AuthorityRules.MinimumForSettlement(decimal.Parse(amount)));

    [Theory]
    [InlineData("0", false, Position.ClaimsManager)]
    [InlineData("3000", false, Position.ClaimsManager)]
    [InlineData("25000.01", false, Position.HeadOfClaims)]
    [InlineData("100000.01", false, Position.ExecutiveApprover)]
    [InlineData(null, false, Position.HeadOfClaims)]
    [InlineData(null, true, Position.ExecutiveApprover)]
    public void Declines_need_a_manager_or_higher(string? assessed, bool mayExceed, Position expected) =>
        Assert.Equal(expected, AuthorityRules.MinimumForDecline(assessed == null ? null : decimal.Parse(assessed), mayExceed));

    [Theory]
    [InlineData("20000.00", false, Position.FinanceManager)]
    [InlineData("20000.01", false, Position.HeadOfFinance)]
    [InlineData("100.00", true, Position.HeadOfFinance)]
    public void Release_route_uses_the_whole_approved_total(string total, bool escalated, Position expected) =>
        Assert.Equal(expected, AuthorityRules.MinimumForRelease(decimal.Parse(total), escalated));

    [Fact]
    public void Available_counts_paid_and_open_payments_once()
    {
        Payment P(decimal amount, PaymentStatus status) => new() { Amount = amount, Status = status };
        Assert.Equal(4_500m, AuthorityRules.Available(8_000m, [P(2_000m, PaymentStatus.Paid), P(1_500m, PaymentStatus.PendingReview), P(900m, PaymentStatus.Failed), P(700m, PaymentStatus.Cancelled)]));
        Assert.Equal(6_500m, AuthorityRules.Available(8_000m, [P(1_500m, PaymentStatus.Unknown)]));
    }

    [Fact]
    public void Delegations_must_be_current_and_cover_the_total()
    {
        var day = new DateOnly(2026, 12, 28);
        Delegation D(decimal? limit, DateOnly from, DateOnly? until) => new() { Kind = DelegationKind.ClaimsDecision, Limit = limit, ValidFrom = from, ValidUntil = until };
        Delegation? Find(Delegation d, decimal total) => AuthorityRules.Current([d], DelegationKind.ClaimsDecision, total, day);
        Assert.NotNull(Find(D(5_000m, day, null), 5_000m));
        Assert.Null(Find(D(5_000m, day, null), 5_000.01m));
        Assert.Null(Find(D(5_000m, day.AddDays(1), null), 1m));
        Assert.Null(Find(D(5_000m, day.AddDays(-9), day), 1m));
        Assert.Null(AuthorityRules.Current([D(null, day, null)], DelegationKind.PaymentRelease, 1m, day));
    }
}
