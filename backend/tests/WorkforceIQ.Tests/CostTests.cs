using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkforceIQ.Api;

namespace WorkforceIQ.Tests;

[Collection("app")]
public class CostTests(App app)
{
    static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Pacific/Auckland"));
    static DateOnly Month => new(Today.Year, Today.Month, 1);

    static object Time(DateOnly date, string start, string finish, int? claim = null, int pause = 0, int? replaces = null, Guid? request = null) => new
    { requestId = request ?? Guid.NewGuid(), date, start = start + ":00", finish = finish + ":00", breakMinutes = pause, note = "Checked the evidence.", claimId = claim, replacesId = replaces, correctionReason = replaces == null ? null : "Wrong finish time." };

    static object Fee(decimal amount, string? invoice = null, string supplier = "Harbour Assessors", Guid? request = null) => new
    { requestId = request ?? Guid.NewGuid(), supplier, invoice = invoice ?? Guid.NewGuid().ToString("N")[..10], description = "Site visit and report", amount, incurredOn = Today };

    /// <summary>Test claims are registered today, so they are moved back to leave room for work on earlier days.</summary>
    async Task Earlier(Case c) => await app.Data(async db => await db.Claims.Where(x => x.Id == c.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ReceivedOn, Today.AddDays(-20))));

    /// <summary>A day in the past on which this person has nothing recorded.</summary>
    async Task<DateOnly> FreeDay(string who)
    {
        var day = Today.AddDays(-1);
        await app.Data(async db => { var used = await db.TimeEntries.Where(e => e.Employee.Email.StartsWith(who)).Select(e => e.Date).ToListAsync(); while (used.Contains(day)) day = day.AddDays(-1); });
        return day;
    }

    async Task<int> LastFee(Case c) => (await c.See("helen.moore")).GetProperty("costs").GetProperty("fees")[0].GetProperty("id").GetInt32();
    async Task<JsonElement> Handling(Case c, string who = "helen.moore") => (await c.See(who)).GetProperty("costs").GetProperty("handling");
    static decimal Num(JsonElement e, string name) => e.GetProperty(name).GetDecimal();

    [Fact]
    public async Task The_example_in_the_requirements_adds_up()
    {
        var c = await Case.Approved(app, 8_000m);
        await Earlier(c);
        var officer = await c.Officer();
        await officer.Do("/hours", Time(await FreeDay(officer.Name), "09:00", "13:30", c.Id, 30));
        var manager = await app.As("grace.wilson");
        await manager.Do("/hours", Time(await FreeDay(manager.Name), "09:00", "10:00", c.Id));
        await officer.Do($"{c.Path}/fees", Fee(350m));
        Assert.Equal(225m, Num(await Handling(c), "total"));
        await manager.Do($"{c.Path}/fees/{await LastFee(c)}/decide", new { approve = true, reason = "Matches the visit." });
        await c.Pay(8_000m);
        var cost = await Handling(c);
        Assert.Equal((225m, 350m, 575m, 8_000m), (Num(cost, "staff"), Num(cost, "fees"), Num(cost, "total"), Num(cost, "paid")));
    }

    [Fact]
    public async Task Staff_cost_is_only_for_people_who_manage_costs()
    {
        var c = await Case.Approved(app, 3_000m);
        foreach (var who in new[] { "helen.moore", "david.clark", "ruby.evans", "sarah.king" }) Assert.NotEqual(JsonValueKind.Null, (await Handling(c, who)).ValueKind);
        foreach (var who in new[] { "grace.wilson", "liam.walker" }) Assert.Equal(JsonValueKind.Null, (await Handling(c, who)).ValueKind);
        foreach (var who in new[] { "mia.carter", "noah.bennett" }) Assert.Equal(JsonValueKind.Null, (await c.See(who)).GetProperty("costs").ValueKind);
        foreach (var who in new[] { "grace.wilson", "liam.walker", "mia.carter", "noah.bennett", "priya.shah", "alex.young" }) Assert.Equal(403, await (await app.As(who)).GetStatus("/costs"));
        Assert.DoesNotContain("hourlyCost", (await (await app.As("liam.walker")).Get("/hours")).ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_correction_keeps_the_original_and_counts_once()
    {
        var ana = await app.As("ana.reid");
        var day = await FreeDay("ana.reid");
        var form = Time(day, "09:00", "11:00");
        await Task.WhenAll(ana.Do("/hours", form), ana.Do("/hours", form));
        async Task<List<JsonElement>> Entries() => (await ana.Get("/hours")).GetProperty("entries").EnumerateArray().Where(e => e.GetProperty("date").GetString() == day.ToString("yyyy-MM-dd")).ToList();
        var first = Assert.Single(await Entries()).GetProperty("id").GetInt32();
        await ana.Refused(409, "/hours", Time(day, "10:30", "12:00"));
        await ana.Do("/hours", Time(day, "11:00", "12:00"));
        await ana.Do("/hours", Time(day, "09:00", "10:00", replaces: first));
        await ana.Refused(409, "/hours", Time(day, "09:00", "09:30", replaces: first));
        var now = await Entries();
        Assert.Equal(3, now.Count);
        Assert.Equal(120, now.Where(e => !e.GetProperty("replaced").GetBoolean()).Sum(e => e.GetProperty("minutes").GetInt32()));
        await (await app.As("liam.walker")).Refused(404, "/hours", Time(day, "09:00", "10:00", replaces: first));
    }

    [Fact]
    public async Task Hours_must_make_sense()
    {
        var tom = await app.As("tom.fraser");
        var day = await FreeDay("tom.fraser");
        await tom.Refused(422, "/hours", Time(day, "11:00", "10:00"));
        await tom.Refused(422, "/hours", Time(day, "09:00", "10:00", pause: 60));
        await tom.Refused(422, "/hours", Time(Today.AddDays(1), "09:00", "10:00"));
        await tom.Refused(422, "/hours", Time(Today.AddDays(-61), "09:00", "10:00"));
        // Whatever can be added late can also be found again and corrected.
        await tom.Do("/hours", Time(Today.AddDays(-60), "09:00", "10:00"));
        Assert.Contains((await tom.Get("/hours")).GetProperty("entries").EnumerateArray(), e => e.GetProperty("date").GetString() == Today.AddDays(-60).ToString("yyyy-MM-dd"));
        var c = await Case.Register(app);
        await (await app.As("ben.foster")).Refused(422, "/hours", Time(day, "09:00", "10:00", c.Id));
        await (await c.Officer()).Refused(422, "/hours", Time(Today.AddDays(-30), "05:00", "05:10", c.Id));
    }

    [Fact]
    public async Task A_supplier_fee_needs_a_second_person()
    {
        var c = await Case.Register(app);
        var grace = await app.As("grace.wilson");
        await grace.Do($"{c.Path}/fees", Fee(900m));
        var id = await LastFee(c);
        await grace.Refused(403, $"{c.Path}/fees/{id}/decide", new { approve = true, reason = "x" });
        await (await c.Officer()).Refused(403, $"{c.Path}/fees/{id}/decide", new { approve = true, reason = "x" });
        await (await app.As("mia.carter")).Refused(403, $"{c.Path}/fees", Fee(1m));
        await (await app.As("noah.bennett")).Refused(404, $"{c.Path}/fees", Fee(1m));
        Assert.DoesNotContain((await grace.Get("/tasks")).GetProperty("fees").EnumerateArray(), f => f.GetProperty("id").GetInt32() == id);
        var tom = await app.As("tom.fraser");
        Assert.Contains((await tom.Get("/tasks")).GetProperty("fees").EnumerateArray(), f => f.GetProperty("id").GetInt32() == id);
        Assert.Equal(0m, Num(await Handling(c), "fees"));
        await tom.Do($"{c.Path}/fees/{id}/decide", new { approve = true, reason = "Agreed." });
        await tom.Refused(409, $"{c.Path}/fees/{id}/decide", new { approve = false, reason = "x" });
        await grace.Refused(409, $"{c.Path}/fees/{id}/withdraw", Case.Because);
        Assert.Equal(900m, Num(await Handling(c), "fees"));
        await grace.Do($"{c.Path}/fees/{id}/reverse", Case.Because);
        Assert.Equal(0m, Num(await Handling(c), "fees"));
    }

    [Fact]
    public async Task One_invoice_is_counted_once()
    {
        var (a, b) = (await Case.Register(app), await Case.Register(app));
        var grace = await app.As("grace.wilson");
        var same = Fee(100m);
        await Task.WhenAll(grace.Do($"{a.Path}/fees", same), grace.Do($"{a.Path}/fees", same));
        Assert.Single((await a.See()).GetProperty("costs").GetProperty("fees").EnumerateArray());
        await grace.Do($"{a.Path}/fees", Fee(200m, "INV-77"));
        await grace.Refused(409, $"{b.Path}/fees", Fee(200m, "inv-77", "harbour assessors"));
        await grace.Do($"{b.Path}/fees", Fee(200m, "INV-77", "Another Supplier"));
        await grace.Do($"{a.Path}/fees/{await LastFee(a)}/withdraw", Case.Because);
        await grace.Do($"{b.Path}/fees", Fee(200m, "INV-77"));
        await grace.Refused(422, $"{a.Path}/fees", Fee(0m));
        await grace.Refused(422, $"{a.Path}/fees", Fee(1.005m));
    }

    [Fact]
    public async Task A_budget_applies_until_a_newer_one()
    {
        var sarah = await app.As("sarah.king");
        async Task<JsonElement> Row(string who) => (await (await app.As(who)).Get("/costs")).GetProperty("departments").EnumerateArray().First(d => d.GetProperty("name").GetString() == "Underwriting");
        var id = (await Row("sarah.king")).GetProperty("id").GetInt32();
        object Budget(decimal monthly, DateOnly from, int? replaces) => new { departmentId = id, from, monthly, reason = "Planned hours.", replacesId = replaces };
        await (await app.As("ruby.evans")).Refused(403, "/budgets", Budget(1m, Month, null));
        await sarah.Refused(422, "/budgets", Budget(1m, Month.AddMonths(-1), null));
        await sarah.Do("/budgets", Budget(9_000m, Month, null));
        await sarah.Refused(409, "/budgets", Budget(9_500m, Month, null));
        var row = await Row("sarah.king");
        await sarah.Do("/budgets", Budget(9_500m, Month.AddMonths(1), row.GetProperty("budgetId").GetInt32()));
        Assert.Equal(9_000m, Num(await Row("sarah.king"), "budget"));
        Assert.Equal(JsonValueKind.Null, (await sarah.Get($"/costs?month={Month.AddMonths(-1):yyyy-MM-dd}")).GetProperty("departments").EnumerateArray().First(d => d.GetProperty("id").GetInt32() == id).GetProperty("budget").ValueKind);
        // The page needs to know what each later month replaces.
        var costs = await sarah.Get("/costs");
        int Ahead(int n) => costs.GetProperty("ahead")[n].GetProperty("budgets").EnumerateArray().First(b => b.GetProperty("departmentId").GetInt32() == id).GetProperty("id").GetInt32();
        Assert.Equal(13, costs.GetProperty("ahead").GetArrayLength());
        Assert.Equal(row.GetProperty("budgetId").GetInt32(), Ahead(0));
        Assert.NotEqual(Ahead(0), Ahead(1));
        Assert.Equal(Ahead(1), Ahead(12));
        await sarah.Get($"/costs?month={costs.GetProperty("earliest").GetString()}");
        // A head sees only their own department.
        Assert.Single((await (await app.As("kate.morgan")).Get("/costs")).GetProperty("departments").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, (await (await app.As("kate.morgan")).Get("/costs")).GetProperty("claims").ValueKind);
    }

    [Fact]
    public async Task The_month_adds_up_and_hides_claims_Finance_cannot_open()
    {
        var c = await Case.Register(app);
        var grace = await app.As("grace.wilson");
        async Task<JsonElement> Claims() => (await (await app.As("sarah.king")).Get("/costs")).GetProperty("departments").EnumerateArray().First(d => d.GetProperty("name").GetString() == "Claims");
        var before = await Claims();
        await grace.Do($"{c.Path}/fees", Fee(7_777m));
        Assert.Equal(Num(before, "waiting") + 7_777m, Num(await Claims(), "waiting"));
        await (await app.As("tom.fraser")).Do($"{c.Path}/fees/{await LastFee(c)}/decide", new { approve = true, reason = "Agreed." });
        var after = await Claims();
        Assert.Equal(Num(before, "total") + 7_777m, Num(after, "total"));
        var reference = (await c.See()).GetProperty("reference").GetString()!;
        var finance = (await (await app.As("sarah.king")).Get("/costs")).GetProperty("claims");
        Assert.DoesNotContain(reference, finance.ToString());
        Assert.True(finance.GetProperty("hidden").GetInt32() > 0);
        Assert.Contains(reference, (await (await app.As("helen.moore")).Get("/costs")).GetProperty("claims").ToString());
    }
}
