using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkforceIQ.Api;

namespace WorkforceIQ.Tests;

[Collection("app")]
public class LedgerTests(App app)
{
    static readonly DateOnly Today = new Desk(null!, TimeProvider.System, new()).Today;

    async Task<int> Prepare(string who = "noah.bennett", DateOnly? to = null) => (await (await app.As(who)).Do("/ledger", new { upTo = to ?? Today }))!.Value.GetProperty("id").GetInt32();
    async Task<JsonElement> Overview() => await (await app.As("ruby.evans")).Get("/ledger");
    async Task<JsonElement> Batch(int id) => await (await app.As("ruby.evans")).Get($"/ledger/{id}");

    async Task Matches()
    {
        foreach (var c in (await Overview()).GetProperty("checks").EnumerateArray()) Assert.True(c.GetProperty("difference").GetDecimal() == 0, c.ToString());
        var balances = (await Overview()).GetProperty("balances").EnumerateArray().ToList();
        Assert.Equal(balances.Sum(b => b.GetProperty("debit").GetDecimal()), balances.Sum(b => b.GetProperty("credit").GetDecimal()));
    }

    /// <summary>Leaves nothing waiting, so each test only sees its own journals.</summary>
    async Task Empty()
    {
        await app.Data(async db => { await db.LedgerClosings.ExecuteDeleteAsync(); await db.LedgerEntries.ExecuteDeleteAsync(); await db.LedgerBatches.ExecuteDeleteAsync(); });
        await (await app.As("ruby.evans")).Do($"/ledger/{await Prepare()}/send");
    }

    [Fact]
    public async Task A_payment_reaches_the_accounts_once_and_two_people_are_needed()
    {
        await Empty();
        var c = await Case.Approved(app, 4_000m);
        await c.Pay(4_000m);
        await Matches();

        var id = await Prepare("ruby.evans");
        var b = await Batch(id);
        Assert.Equal(2, b.GetProperty("count").GetInt32());
        Assert.Contains(b.GetProperty("entries").EnumerateArray(), e => (e.GetProperty("debit").GetString(), e.GetProperty("credit").GetString(), e.GetProperty("amount").GetDecimal()) == ("810", "090", 4_000m));

        await (await app.As("noah.bennett")).Refused(409, "/ledger", new { upTo = Today });
        await (await app.As("noah.bennett")).Refused(403, $"/ledger/{id}/send");
        await (await app.As("ruby.evans")).Refused(403, $"/ledger/{id}/send");
        var sarah = await app.As("sarah.king");
        async Task<(decimal Posted, decimal Coming)> Bank() { var b = (await Overview()).GetProperty("checks")[0]; return (b.GetProperty("posted").GetDecimal(), b.GetProperty("coming").GetDecimal()); }
        var before = await Bank();
        Assert.Equal(4_000m, before.Coming);
        await sarah.Do($"/ledger/{id}/send");
        Assert.Equal((before.Posted + 4_000m, 0m), await Bank());
        await sarah.Refused(409, $"/ledger/{id}/send");
        await sarah.Refused(409, $"/ledger/{id}/cancel", new { text = "Too late." });
        await (await app.As("noah.bennett")).Refused(409, "/ledger", new { upTo = Today });
        await Matches();
    }

    [Fact]
    public async Task Two_people_preparing_at_once_make_one_batch()
    {
        await Empty();
        await Case.Approved(app, 1_500m);
        var (noah, ruby) = (await app.As("noah.bennett"), await app.As("ruby.evans"));
        var codes = await Task.WhenAll(noah.Client.PostAsync("/api/v1/ledger", Body()), ruby.Client.PostAsync("/api/v1/ledger", Body()));
        Assert.Equal([200, 409], codes.Select(r => (int)r.StatusCode).Order());
        static HttpContent Body() => System.Net.Http.Json.JsonContent.Create(new { upTo = Today });
    }

    [Fact]
    public async Task A_cancelled_batch_gives_its_journals_back()
    {
        await Empty();
        await Case.Approved(app, 2_000m);
        var id = await Prepare();
        await (await app.As("noah.bennett")).Do($"/ledger/{id}/cancel", new { text = "Wrong day." });
        Assert.Equal(1, (await Batch(id)).GetProperty("count").GetInt32());
        Assert.Equal(1, (await Overview()).GetProperty("waiting")[0].GetProperty("count").GetInt32());
        await Matches();
        Assert.Equal(1, (await Batch(await Prepare())).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task A_closed_month_refuses_journals_until_their_dates_are_moved()
    {
        await Empty();
        var month = CostRules.MonthOf(Today).AddMonths(-1);
        var (noah, ruby, sarah) = (await app.As("noah.bennett"), await app.As("ruby.evans"), await app.As("sarah.king"));
        await ruby.Refused(403, "/ledger/close", new { month });
        await sarah.Refused(422, "/ledger/close", new { month = CostRules.MonthOf(Today) });
        // An unposted batch from that month keeps it open.
        var early = await Case.Approved(app, 1_000m);
        await app.Data(async db => await db.Set<Proposal>().Where(p => p.ClaimId == early.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.DecidedAt, Desk.EndOf(month.AddDays(4)))));
        await sarah.Refused(409, "/ledger/close", new { month });
        var open = await Prepare();
        await sarah.Refused(409, "/ledger/close", new { month });
        await ruby.Do($"/ledger/{open}/send");
        await sarah.Do("/ledger/close", new { month });
        await sarah.Refused(409, "/ledger/close", new { month });

        // The approval is moved back, as if the bill had only turned up now.
        var c = await Case.Approved(app, 3_000m);
        await app.Data(async db => await db.Set<Proposal>().Where(p => p.ClaimId == c.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.DecidedAt, Desk.EndOf(month.AddDays(9)))));
        var id = await Prepare();
        await ruby.Do($"/ledger/{id}/send");
        Assert.Equal("Rejected", (await Batch(id)).GetProperty("status").GetString());
        await Matches();
        await ruby.Refused(409, $"/ledger/{id}/send");
        await noah.Do($"/ledger/{id}/move");
        var entry = (await Batch(id)).GetProperty("entries")[0];
        Assert.Equal((month.AddDays(9).ToString("yyyy-MM-dd"), month.AddMonths(1).ToString("yyyy-MM-dd")), (entry.GetProperty("date").GetString(), entry.GetProperty("postOn").GetString()));
        await ruby.Do($"/ledger/{id}/send");
        Assert.Equal("Accepted", (await Batch(id)).GetProperty("status").GetString());
        await Matches();
    }

    [Fact]
    public async Task Only_finance_and_the_executive_see_the_accounts()
    {
        foreach (var who in new[] { "mia.carter", "grace.wilson", "helen.moore", "priya.shah", "kate.morgan", "alex.young" }) Assert.Equal(403, await (await app.As(who)).GetStatus("/ledger"));
        Assert.Equal(200, await (await app.As("david.clark")).GetStatus("/ledger"));
        await (await app.As("david.clark")).Refused(403, "/ledger", new { upTo = Today });
        await (await app.As("noah.bennett")).Refused(422, "/ledger", new { upTo = Today.AddDays(1) });
    }

    [Fact]
    public void Premium_is_earned_day_by_day_and_stops_when_cover_is_cancelled()
    {
        var p = new InsurancePolicy { StartsOn = new(2026, 1, 1), EndsOn = new(2027, 1, 1), Versions = [new() { Number = 1, From = new(2026, 1, 1), Premium = 365 }, new() { Number = 2, From = new(2026, 7, 1), Premium = 730 }] };
        Assert.Equal(31, LedgerRules.Earned([p], new(2026, 1, 1), new(2026, 2, 1)));
        Assert.Equal(62, LedgerRules.Earned([p], new(2026, 7, 1), new(2026, 8, 1)));
        (p.EndsOn, p.CancelledAt) = (new(2026, 7, 11), DateTimeOffset.UtcNow);
        Assert.Equal(20, LedgerRules.Earned([p], new(2026, 7, 1), new(2026, 8, 1)));
        Assert.Equal(0, LedgerRules.Earned([p], new(2026, 8, 1), new(2026, 9, 1)));
    }
}
