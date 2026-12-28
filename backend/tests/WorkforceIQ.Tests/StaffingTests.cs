using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkforceIQ.Api;

namespace WorkforceIQ.Tests;

[Collection("app")]
public class StaffingTests(App app)
{
    static readonly DateOnly Today = new Desk(null!, TimeProvider.System, new()).Today;

    async Task<int> Id(string name)
    {
        var id = 0;
        await app.Data(async db => id = await db.Employees.Where(e => e.Email.StartsWith(name)).Select(e => e.Id).FirstAsync());
        return id;
    }

    /// <summary>Records days away as this person, runs the test, and always removes them again, because the people are shared by all tests.</summary>
    async Task WhileAway(string who, int from, int until, string? cover, Func<int, Task> test)
    {
        var person = await app.As(who);
        await person.Do("/away", new { from = Today.AddDays(from), until = Today.AddDays(until), coverId = cover == null ? (int?)null : await Id(cover) });
        var id = (await person.Get("/week")).GetProperty("away").EnumerateArray().Last().GetProperty("id").GetInt32();
        try { await test(id); }
        finally { await person.Do($"/away/{id}/cancel"); }
    }

    [Fact]
    public async Task Work_due_while_someone_is_away_goes_to_their_cover()
    {
        var claim = await Case.Register(app);
        var officer = (await claim.Officer()).Name;
        var cover = officer == "liam.walker" ? "ana.reid" : "liam.walker";
        await WhileAway(officer, 0, 14, cover, async _ =>
        {
            Assert.Equal(cover, (await claim.OpenTask()).Who);
            Assert.Equal(cover, (await claim.Officer()).Name);
            Assert.Contains((await claim.See()).GetProperty("history").EnumerateArray(), h => h.GetProperty("detail").GetString()!.Contains("is away"));
            // A new claim does not go to the person who is away either.
            Assert.Equal(cover, (await (await Case.Register(app, 2)).OpenTask()).Who);
            Assert.Contains((await (await app.As(cover)).Get("/week")).GetProperty("covering").EnumerateArray(), c => app.Named(c.GetProperty("employee")) == officer);
        });
        // The claim does not change hands a second time.
        Assert.Equal(cover, (await claim.OpenTask()).Who);
    }

    [Fact]
    public async Task Work_due_after_the_days_away_stays()
    {
        var claim = await Case.Register(app);
        var officer = (await claim.Officer()).Name;
        await WhileAway(officer, 30, 40, null, async _ => Assert.Equal(officer, (await claim.OpenTask()).Who));
    }

    [Fact]
    public async Task Standing_in_does_not_raise_an_approval_limit()
    {
        var claim = await (await (await Case.Register(app)).WithEvidence()).Propose(Case.Settlement(12_000));
        var manager = (await claim.OpenTask()).Who!;
        await WhileAway(manager, 0, 5, null, async _ =>
        {
            var next = (await claim.OpenTask()).Who!;
            Assert.NotEqual(manager, next);
            Assert.DoesNotContain(next, new[] { "liam.walker", "ana.reid" });
            await (await app.As("liam.walker")).Refused(403, $"{claim.Path}/proposals/{await claim.Proposal()}/decide", Case.Because);
            await claim.Decide(next);
        });
    }

    [Fact]
    public async Task New_claims_go_to_someone_who_handles_that_insurance_and_the_manager_can_choose_otherwise()
    {
        var grace = await app.As("grace.wilson");
        var liam = await Id("liam.walker");
        try
        {
            await grace.Do($"/team/{liam}/skills", new { products = new[] { "Car" } });
            for (var n = 0; n < 3; n++) Assert.Equal("ana.reid", (await (await Case.Register(app)).OpenTask()).Who);
            var claim = await Case.Register(app);
            var task = (await grace.Get(claim.Path)).GetProperty("tasks").EnumerateArray().Single(t => t.GetProperty("status").GetString() == "Open");
            var first = task.GetProperty("options").GetProperty("people")[0];
            Assert.Equal("Liam Walker", first.GetProperty("name").GetString());
            Assert.Contains("Does not usually handle house claims.", first.GetProperty("why").GetString());
            await grace.Do($"/tasks/{task.GetProperty("id").GetInt32()}/reassign", new { employeeId = liam, reason = "He is learning this." });
            // The program leaves a manager's choice alone.
            await (await app.As("mia.carter")).Get(claim.Path);
            await claim.WithEvidence();
            Assert.Equal("liam.walker", (await claim.OpenTask()).Who);
            var house = (await grace.Get("/team")).GetProperty("coverage").EnumerateArray().Single(c => c.GetProperty("product").GetString() == "House");
            Assert.Equal("Ana Reid", Assert.Single(house.GetProperty("people").EnumerateArray()).GetProperty("name").GetString());
            Assert.Contains("at least one", await grace.Refused(422, $"/team/{liam}/skills", new { products = Array.Empty<string>() }));
        }
        finally { await grace.Do($"/team/{liam}/skills", new { products = new[] { "House", "Contents", "Car" } }); }
    }

    [Fact]
    public async Task A_decision_given_to_a_manager_stays_with_that_manager()
    {
        var claim = await (await (await Case.Register(app)).WithEvidence()).Propose(Case.Settlement(900));
        var (_, _, who, id) = await claim.OpenTask();
        Assert.Contains(who, new[] { "liam.walker", "ana.reid" });
        await (await app.As("helen.moore")).Do($"/tasks/{id}/reassign", new { employeeId = await Id("tom.fraser"), reason = "A second pair of eyes." });
        Assert.Equal("tom.fraser", (await claim.OpenTask()).Who);
    }

    [Fact]
    public async Task Work_cannot_be_given_to_someone_who_is_away()
    {
        var claim = await Case.Register(app);
        var officer = (await claim.Officer()).Name;
        var other = officer == "liam.walker" ? "ana.reid" : "liam.walker";
        await WhileAway(other, 0, 14, null, async _ =>
        {
            var grace = await app.As("grace.wilson");
            var task = (await grace.Get(claim.Path)).GetProperty("tasks").EnumerateArray().Single(t => t.GetProperty("status").GetString() == "Open");
            Assert.Empty(task.GetProperty("options").GetProperty("people").EnumerateArray());
            Assert.Single(task.GetProperty("options").GetProperty("away").EnumerateArray());
            Assert.Contains("away", await grace.Refused(409, $"/tasks/{task.GetProperty("id").GetInt32()}/reassign", new { employeeId = await Id(other), reason = "Please." }));
        });
    }

    [Fact]
    public async Task Days_away_are_checked()
    {
        var liam = await app.As("liam.walker");
        object Days(int from, int until, int? cover = null, int? who = null) => new { from = Today.AddDays(from), until = Today.AddDays(until), coverId = cover, employeeId = who };
        await liam.Refused(422, "/away", Days(-1, 3));
        await liam.Refused(422, "/away", Days(5, 4));
        await liam.Refused(422, "/away", Days(200, 201, await Id("noah.bennett")));
        await liam.Refused(404, "/away", Days(200, 201, null, await Id("ana.reid")));
        await (await app.As("ruby.evans")).Refused(404, "/away", Days(200, 201, null, await Id("liam.walker")));
        await WhileAway("liam.walker", 200, 205, "ana.reid", async id =>
        {
            Assert.Contains("already", await liam.Refused(409, "/away", Days(205, 210)));
            await (await app.As("ana.reid")).Refused(409, "/away", Days(203, 207, await Id("liam.walker")));
            await (await app.As("ana.reid")).Refused(404, $"/away/{id}/cancel");
            await liam.Refused(404, $"/team/{await Id("ana.reid")}/skills", new { products = new[] { "Car" } });
        });
    }

    [Fact]
    public async Task Days_away_and_a_claim_change_at_the_same_moment_do_not_block_each_other()
    {
        var grace = await app.As("grace.wilson");
        for (var n = 0; n < 12; n++)
        {
            var claim = await Case.Register(app);
            var officer = await claim.Officer();
            var evidence = (await claim.See()).GetProperty("evidence")[0].GetProperty("id").GetInt32();
            // The officer writes on the claim while the manager records that officer as away. The second one may be refused, but never fails.
            var days = grace.Do("/away", new { from = Today, until = Today.AddDays(10), employeeId = await Id(officer.Name) });
            var change = await officer.Client.PostAsJsonAsync($"/api/v1{claim.Path}/evidence/{evidence}", new { status = "Received", note = "Received by upload." });
            await days;
            Assert.True((int)change.StatusCode is 204 or 403, $"{(int)change.StatusCode}");
            var id = (await officer.Get("/week")).GetProperty("away")[0].GetProperty("id").GetInt32();
            var open = await claim.OpenTask();
            await officer.Do($"/away/{id}/cancel");
            Assert.NotEqual(officer.Name, open.Who);
        }
    }

    [Fact]
    public async Task A_stand_in_who_is_away_too_is_shown()
    {
        await WhileAway("liam.walker", 300, 303, "ana.reid", async _ => await WhileAway("ana.reid", 302, 304, null, async _ =>
        {
            Assert.True((await (await app.As("liam.walker")).Get("/week")).GetProperty("away")[0].GetProperty("coverAway").GetBoolean());
            Assert.True((await (await app.As("ana.reid")).Get("/week")).GetProperty("covering")[0].GetProperty("clash").GetBoolean());
        }));
    }

    [Fact]
    public async Task Days_away_have_no_free_hours()
    {
        await WhileAway("ana.reid", 0, 30, null, async _ =>
            Assert.All((await (await app.As("ana.reid")).Get("/week")).GetProperty("plan").EnumerateArray(), d => Assert.Equal(0, d.GetProperty("available").GetDecimal())));
    }
}
