using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkforceIQ.Api;

namespace WorkforceIQ.Tests;

public class CoverRuleTests
{
    static Quote House(decimal sum = 800_000m) => new() { SumInsured = sum, Excess = 500, YearBuilt = 2005, StartsOn = new(2026, 12, 28) };

    [Fact]
    public void The_standard_price_has_no_extras()
    {
        var (total, lines) = CoverRules.Price(House(), 2026);
        Assert.Equal(1_260m, total);
        Assert.Single(lines);
    }

    [Fact]
    public void The_lines_always_add_up_to_the_price()
    {
        var q = House(733_333.33m);
        (q.YearBuilt, q.Construction, q.FloodRisk, q.Occupancy, q.DeclaredClaims, q.KnownClaims, q.Excess, q.Loading) = (1900, Construction.Other, FloodRisk.Some, Occupancy.Tenant, 1, 2, 2_000, 12.5m);
        var (total, lines) = CoverRules.Price(q, 2026);
        Assert.Equal(lines.Sum(l => l.Amount), total);
        Assert.Contains(lines, l => l.Label == "Earlier claims (+20%)");
        Assert.Contains(lines, l => l.Label == "Chosen excess (-10%)");
    }

    [Theory]
    [InlineData(1_000_000, 0)]
    [InlineData(1_000_000.01, 1)]
    public void The_automatic_limit_includes_the_limit(decimal sum, int reasons) => Assert.Equal(reasons, CoverRules.ReferralReasons(House(sum), null).Count);

    [Fact]
    public void A_large_increase_needs_a_person()
    {
        Assert.Empty(CoverRules.ReferralReasons(House(600_000m), 500_000m));
        Assert.Single(CoverRules.ReferralReasons(House(600_000.01m), 500_000m));
    }

    [Fact]
    public void Each_risk_needs_a_person()
    {
        var q = House();
        (q.YearBuilt, q.Construction, q.FloodRisk, q.Occupancy, q.DeclaredClaims, q.KnownClaims) = (1939, Construction.Other, FloodRisk.Unknown, Occupancy.Empty, 1, 3);
        Assert.Equal(6, CoverRules.ReferralReasons(q, null).Count);
    }

    [Fact]
    public void Part_of_a_year_costs_its_share()
    {
        Assert.Equal(365m, CoverRules.Share(365m, new(2026, 7, 1), new(2026, 7, 1), new(2027, 7, 1)));
        Assert.Equal(-1m, CoverRules.Share(-365m, new(2027, 6, 30), new(2026, 7, 1), new(2027, 7, 1)));
    }

    [Fact]
    public void Small_differences_in_an_address_are_the_same_house()
    {
        Assert.Equal(CoverRules.SameHouse("14 Kowhai Lane, Mount Eden"), CoverRules.SameHouse("14  kowhai lane mount eden."));
        Assert.NotEqual(CoverRules.SameHouse("1/4 Kowhai Lane"), CoverRules.SameHouse("14 Kowhai Lane"));
    }

    [Fact]
    public void An_old_loss_keeps_the_old_cover()
    {
        var p = new InsurancePolicy { StartsOn = new(2026, 1, 1), EndsOn = new(2027, 1, 1), Versions = [new() { Number = 1, From = new(2026, 1, 1), SumInsured = 1 }, new() { Number = 2, From = new(2026, 6, 1), SumInsured = 2 }] };
        Assert.Equal(1, p.TermsOn(new(2026, 5, 31)).SumInsured);
        Assert.Equal(2, p.TermsOn(new(2026, 6, 1)).SumInsured);
    }
}

[Collection("app")]
public class CoverTests(App app)
{
    static readonly object Yes = new { identityChecked = true, note = "Agreed by phone." };
    static string Day(int ahead) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Pacific/Auckland")).AddDays(ahead).ToString("yyyy-MM-dd");
    static string Unique(string s) => s + Guid.NewGuid().ToString("N")[..8];

    async Task<int> Customer()
    {
        var name = Unique("Test Person ");
        return (await (await app.As("mia.carter")).Do("/customers", new { requestId = Guid.NewGuid(), name, email = name.Replace(" ", "") + "@customer.example", phone = "021 000", identityChecked = true }))!.Value.GetProperty("id").GetInt32();
    }

    static object House(int customer, decimal sum = 800_000m, string kind = "New", int? policy = null, string? address = null, int start = 0, int year = 2005, int claims = 0, string occupancy = "Owner", decimal excess = 500) => new
    {
        requestId = Guid.NewGuid(), kind, customerId = customer, policyId = policy, insuredItem = address ?? Unique("5 Test Street "), yearBuilt = year, construction = "Timber", floodRisk = "None", occupancy, declaredClaims = claims,
        sumInsured = sum, excess, startsOn = Day(start),
    };

    async Task<int> Quote(object body) => (await (await app.As("mia.carter")).Do("/quotes", body))!.Value.GetProperty("id").GetInt32();
    async Task<JsonElement> See(int quote, string who = "mia.carter") => await (await app.As(who)).Get($"/quotes/{quote}");
    async Task<int> Issue(object body)
    {
        var id = await Quote(body);
        await (await app.As("mia.carter")).Do($"/quotes/{id}/accept", Yes);
        return (await See(id)).GetProperty("policy").GetProperty("id").GetInt32();
    }

    [Fact]
    public async Task An_ordinary_house_goes_from_customer_to_policy_to_claim()
    {
        var mia = await app.As("mia.carter");
        var customer = await Customer();
        var quote = await Quote(House(customer));
        var q = await See(quote);
        Assert.Equal("Ready", q.GetProperty("status").GetString());
        Assert.Equal(1_260m, q.GetProperty("premium").GetDecimal());
        Assert.Empty((await mia.Get($"/customers/{customer}")).GetProperty("policies").EnumerateArray());
        await mia.Refused(422, $"/quotes/{quote}/accept", new { identityChecked = false, note = "x" });
        await mia.Do($"/quotes/{quote}/accept", Yes);
        await mia.Refused(409, $"/quotes/{quote}/accept", Yes);
        var policy = (await See(quote)).GetProperty("policy").GetProperty("id").GetInt32();
        Assert.Equal("Active", (await mia.Get($"/policies/{policy}")).GetProperty("state").GetString());
        await mia.Do("/claims", new { requestId = Guid.NewGuid(), policyId = policy, lossDate = Day(0), whatHappened = "Storm", affectedAreas = "Roof", contactChannel = "Email" });
        Assert.Single((await mia.Get($"/customers/{customer}")).GetProperty("claims").EnumerateArray());
    }

    [Fact]
    public async Task The_same_form_twice_makes_one_record()
    {
        var mia = await app.As("mia.carter");
        var name = Unique("Twice ");
        var form = new { requestId = Guid.NewGuid(), name, email = name.Replace(" ", "") + "@customer.example", phone = "1", identityChecked = true };
        var both = await Task.WhenAll(mia.Do("/customers", form), mia.Do("/customers", form));
        Assert.Equal(both[0]!.Value.ToString(), both[1]!.Value.ToString());
        await mia.Refused(409, "/customers", new { requestId = Guid.NewGuid(), name = "Other", email = form.email.ToUpperInvariant(), phone = "1", identityChecked = true });
        var quote = House(both[0]!.Value.GetProperty("id").GetInt32());
        var quotes = await Task.WhenAll(mia.Do("/quotes", quote), mia.Do("/quotes", quote));
        Assert.Equal(quotes[0]!.Value.ToString(), quotes[1]!.Value.ToString());
    }

    [Theory]
    [InlineData("1000000.01", "ben.foster", "priya.shah")]
    [InlineData("1500000", "ben.foster", "priya.shah")]
    [InlineData("1500000.01", "priya.shah", "kate.morgan")]
    public async Task A_personal_limit_covers_the_whole_sum(string sum, string tooLow, string enough)
    {
        var id = await Quote(House(await Customer(), decimal.Parse(sum, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal("Referred", (await See(id)).GetProperty("status").GetString());
        await (await app.As("mia.carter")).Refused(409, $"/quotes/{id}/accept", Yes);
        await (await app.As(tooLow)).Refused(403, $"/quotes/{id}/decide", new { accept = true, reason = "Fine." });
        Assert.Contains((await (await app.As(enough)).Get("/tasks")).GetProperty("quotes").EnumerateArray(), q => q.GetProperty("id").GetInt32() == id);
        Assert.DoesNotContain((await (await app.As(tooLow)).Get("/tasks")).GetProperty("quotes").EnumerateArray(), q => q.GetProperty("id").GetInt32() == id);
        await (await app.As(enough)).Do($"/quotes/{id}/decide", new { accept = true, reason = "Fine." });
        await (await app.As("mia.carter")).Do($"/quotes/{id}/accept", Yes);
    }

    [Fact]
    public async Task An_underwriter_can_add_terms_or_decline()
    {
        var customer = await Customer();
        var id = await Quote(House(customer, occupancy: "Empty"));
        var ben = await app.As("ben.foster");
        await ben.Refused(422, $"/quotes/{id}/decide", new { accept = true, reason = "x", excess = 250 });
        await ben.Do($"/quotes/{id}/decide", new { accept = true, reason = "Checked every week.", loading = 10, excess = 1000, conditions = "Someone checks the house every week." });
        var q = await See(id);
        Assert.Equal(1_260m * 1.45m, q.GetProperty("premium").GetDecimal());
        await ben.Refused(409, $"/quotes/{id}/decide", new { accept = false, reason = "x" });
        await (await app.As("mia.carter")).Do($"/quotes/{id}/accept", Yes);
        var policy = await (await app.As("mia.carter")).Get($"/policies/{(await See(id)).GetProperty("policy").GetProperty("id").GetInt32()}");
        Assert.Contains("every week", policy.GetProperty("now").GetProperty("conditions").GetString());
        var other = await Quote(House(customer, occupancy: "Empty"));
        await ben.Do($"/quotes/{other}/decide", new { accept = false, reason = "Empty for two years." });
        await (await app.As("mia.carter")).Refused(409, $"/quotes/{other}/accept", Yes);
    }

    [Fact]
    public async Task One_house_is_never_insured_twice()
    {
        var address = Unique("9 Double Road ");
        var (a, b) = (await Customer(), await Customer());
        var (first, second) = (await Quote(House(a, address: address)), await Quote(House(b, address: address.ToUpperInvariant() + ".")));
        var mia = await app.As("mia.carter");
        var results = await Task.WhenAll(new[] { first, second }.Select(id => mia.Client.PostAsJsonAsync($"/api/v1/quotes/{id}/accept", Yes)));
        Assert.Equal([204, 409], results.Select(r => (int)r.StatusCode).Order());
        await mia.Refused(409, "/quotes", House(b, address: address));
    }

    [Fact]
    public async Task A_change_keeps_the_old_cover_for_old_losses()
    {
        var mia = await app.As("mia.carter");
        var customer = await Customer();
        var policy = await Issue(House(customer));
        var change = await Quote(House(customer, 850_000m, "Change", policy, start: 10));
        var stale = await Quote(House(customer, 860_000m, "Change", policy, start: 10));
        Assert.True((await See(change)).GetProperty("adjustment").GetDecimal() is > 57 and < 60);
        await mia.Do($"/quotes/{change}/accept", Yes);
        await mia.Refused(409, $"/quotes/{stale}/accept", Yes);
        Assert.Equal(800_000m, (await mia.Get($"/policies/{policy}")).GetProperty("now").GetProperty("sumInsured").GetDecimal());
        await app.Data(async db =>
        {
            var p = await db.Policies.Include(p => p.Versions).FirstAsync(p => p.Id == policy);
            Assert.Equal(850_000m, p.TermsOn(DateOnly.Parse(Day(10))).SumInsured);
        });
        await mia.Refused(422, "/quotes", House(customer, 800_000m, "Change", policy, start: 5));
        Assert.Equal("Referred", (await See(await Quote(House(customer, 1_000_000m + 21_000m, "Change", policy, start: 10)))).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Renewal_opens_near_the_end_and_happens_once()
    {
        var mia = await app.As("mia.carter");
        var customer = await Customer();
        var policy = await Issue(House(customer));
        await mia.Refused(409, "/quotes", House(customer, kind: "Renewal", policy: policy));
        Assert.Matches("from [0-9]+ [A-Z][a-z]{2} [0-9]{4}", (await mia.Get($"/policies/{policy}")).GetProperty("canRenew").GetProperty("why").GetString());
        await app.Data(async db => { var p = await db.Policies.FirstAsync(p => p.Id == policy); p.StartsOn = p.StartsOn.AddDays(-320); p.EndsOn = p.StartsOn.AddYears(1); await db.SaveChangesAsync(); });
        Assert.Contains((await mia.Get("/renewals")).GetProperty("rows").EnumerateArray(), r => r.GetProperty("id").GetInt32() == policy);
        var (one, two) = (await Quote(House(customer, kind: "Renewal", policy: policy)), await Quote(House(customer, kind: "Renewal", policy: policy)));
        await mia.Do($"/quotes/{one}/accept", Yes);
        await mia.Refused(409, $"/quotes/{two}/accept", Yes);
        var old = await mia.Get($"/policies/{policy}");
        var renewed = await mia.Get($"/policies/{old.GetProperty("renewedAs").GetProperty("id").GetInt32()}");
        Assert.Equal(old.GetProperty("endsOn").GetString(), renewed.GetProperty("startsOn").GetString());
        Assert.Equal("Upcoming", renewed.GetProperty("state").GetString());
    }

    [Fact]
    public async Task Cancelling_ends_cover_and_works_out_the_unused_part()
    {
        var mia = await app.As("mia.carter");
        var customer = await Customer();
        var address = Unique("3 Leaving Lane ");
        var policy = await Issue(House(customer, address: address));
        await mia.Refused(422, $"/policies/{policy}/cancel", new { from = Day(-1), reason = "Sold", identityChecked = true });
        await mia.Do($"/policies/{policy}/cancel", new { from = Day(0), reason = "Sold the house", identityChecked = true });
        var p = await mia.Get($"/policies/{policy}");
        Assert.Equal("Cancelled", p.GetProperty("state").GetString());
        Assert.Equal(1_260m, p.GetProperty("refund").GetDecimal());
        await mia.Refused(409, $"/policies/{policy}/cancel", new { from = Day(0), reason = "Again", identityChecked = true });
        await mia.Refused(409, "/quotes", House(customer, kind: "Change", policy: policy));
        await Issue(House(customer, address: address));
    }

    [Fact]
    public async Task Details_someone_has_not_seen_are_not_overwritten()
    {
        var mia = await app.As("mia.carter");
        var id = await Customer();
        object Edit(string phone, int version) => new { name = "New Name", email = $"new{id}@customer.example", phone, identityChecked = true, version };
        await mia.Do($"/customers/{id}", Edit("1", 1));
        await mia.Refused(409, $"/customers/{id}", Edit("2", 1));
        await mia.Refused(422, $"/customers/{id}", Edit("1", 2));
        Assert.DoesNotContain($"new{id}@", (await mia.Get($"/customers/{id}")).GetProperty("history").ToString());
    }

    [Fact]
    public async Task Earlier_claims_are_found_even_if_the_customer_leaves_them_out()
    {
        var mia = await app.As("mia.carter");
        var customer = await Customer();
        var policy = await Issue(House(customer));
        await mia.Do("/claims", new { requestId = Guid.NewGuid(), policyId = policy, lossDate = Day(0), whatHappened = "Storm", affectedAreas = "Roof", contactChannel = "Email" });
        var q = await See(await Quote(House(customer, claims: 0)));
        Assert.Equal("Referred", q.GetProperty("status").GetString());
        Assert.Contains("our records show 1", q.GetProperty("referralReasons").ToString());
    }

    [Fact]
    public async Task Each_job_only_reaches_its_part()
    {
        var customer = await Customer();
        var quote = await Quote(House(customer, occupancy: "Empty"));
        var policy = await Issue(House(customer));
        foreach (var who in new[] { "noah.bennett", "sarah.king", "alex.young" })
        {
            var p = await app.As(who);
            Assert.Equal(403, await p.GetStatus("/customers"));
            Assert.Equal(403, await p.GetStatus("/quotes"));
            foreach (var path in new[] { $"/customers/{customer}", $"/quotes/{quote}", $"/policies/{policy}" }) Assert.Equal(404, await p.GetStatus(path));
            await p.Refused(404, $"/quotes/{quote}/decide", new { accept = true, reason = "x" });
        }
        var liam = await app.As("liam.walker");
        Assert.Equal(404, await liam.GetStatus($"/quotes/{quote}"));
        Assert.Equal(JsonValueKind.Null, (await liam.Get($"/customers/{customer}")).GetProperty("quotes").ValueKind);
        await liam.Refused(403, "/customers", new { requestId = Guid.NewGuid(), name = "x", email = "x@y.example", phone = "1", identityChecked = true });
        var priya = await app.As("priya.shah");
        Assert.Equal(403, await priya.GetStatus("/claims"));
        Assert.Equal(JsonValueKind.Null, (await priya.Get($"/customers/{customer}")).GetProperty("claims").ValueKind);
        await priya.Refused(403, $"/quotes/{quote}/accept", Yes);
        await priya.Refused(403, "/quotes", House(customer));
        await (await app.As("mia.carter")).Refused(403, $"/quotes/{quote}/decide", new { accept = true, reason = "x" });
    }

    [Fact]
    public async Task A_quote_that_can_no_longer_be_used_leaves_the_queue_and_says_why()
    {
        var (mia, ben) = (await app.As("mia.carter"), await app.As("ben.foster"));
        var customer = await Customer();
        var policy = await Issue(House(customer));
        var waiting = await Quote(House(customer, 970_000m, "Change", policy));
        async Task<bool> Queued(int id) => (await ben.Get("/tasks")).GetProperty("quotes").EnumerateArray().Any(q => q.GetProperty("id").GetInt32() == id);
        Assert.True(await Queued(waiting));
        await mia.Do($"/quotes/{await Quote(House(customer, 890_000m, "Change", policy))}/accept", Yes);
        Assert.False(await Queued(waiting));
        await ben.Refused(409, $"/quotes/{waiting}/decide", new { accept = true, reason = "x" });
        var q = await See(waiting);
        Assert.Contains("policy changed", q.GetProperty("outdated").GetString());
        Assert.False(q.GetProperty("canAccept").GetProperty("allowed").GetBoolean());
        Assert.True(q.GetProperty("canWithdraw").GetProperty("allowed").GetBoolean());

        var address = Unique("7 Twice Street ");
        var (one, two) = (await Quote(House(customer, address: address)), await Quote(House(customer, address: address)));
        await mia.Do($"/quotes/{one}/accept", Yes);
        Assert.Contains("already insured", (await See(two)).GetProperty("outdated").GetString());
        Assert.Equal(JsonValueKind.Null, (await See(one)).GetProperty("outdated").ValueKind);
        bool Expired(JsonElement rows, int id) => rows.EnumerateArray().First(q => q.GetProperty("id").GetInt32() == id).GetProperty("expired").GetBoolean();
        var (all, own) = ((await mia.Get("/quotes")).GetProperty("rows"), (await mia.Get($"/customers/{customer}")).GetProperty("quotes"));
        Assert.Equal((true, true, false), (Expired(all, two), Expired(own, two), Expired(own, one)));
    }

    [Fact]
    public async Task An_offer_ends_on_its_first_day_of_cover_at_the_latest()
    {
        var customer = await Customer();
        Assert.Equal(Day(1), (await See(await Quote(House(customer, start: 1)))).GetProperty("validUntil").GetString());
        Assert.Equal(Day(30), (await See(await Quote(House(customer, start: 60)))).GetProperty("validUntil").GetString());
    }

    [Fact]
    public async Task A_policy_cancelled_from_its_first_day_does_not_block_the_house()
    {
        var mia = await app.As("mia.carter");
        var customer = await Customer();
        var address = Unique("8 Early Lane ");
        var policy = await Issue(House(customer, address: address, start: 10));
        await mia.Do($"/policies/{policy}/cancel", new { from = Day(10), reason = "Needs cover sooner", identityChecked = true });
        await Issue(House(customer, address: address));
    }

    [Fact]
    public async Task A_renewal_can_still_be_agreed_on_its_first_day_but_not_later()
    {
        var mia = await app.As("mia.carter");
        var customer = await Customer();
        async Task<int> Ending(int day)
        {
            var policy = await Issue(House(customer));
            await app.Data(async db => { var p = await db.Policies.FirstAsync(p => p.Id == policy); p.EndsOn = DateOnly.Parse(Day(day)); p.StartsOn = p.EndsOn.AddYears(-1); await db.SaveChangesAsync(); });
            return policy;
        }
        var today = await Ending(0);
        await mia.Do($"/quotes/{await Quote(House(customer, kind: "Renewal", policy: today))}/accept", Yes);
        await mia.Refused(409, "/quotes", House(customer, kind: "Renewal", policy: await Ending(-1)));
    }
}
