using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkforceIQ.Api;
using static WorkforceIQ.Tests.Case;

namespace WorkforceIQ.Tests;

[Collection("app")]
public class ClaimTests(App app)
{
    [Fact]
    public async Task A_leak_goes_from_report_to_closed()
    {
        var c = await Register(app);
        var first = await c.OpenTask();
        Assert.StartsWith("Review ", first.Title);
        Assert.Equal((await c.Officer()).Name, first.Who);
        await c.WithEvidence();
        await c.Propose(Settlement(15_000m));

        var officer = await c.Officer();
        Assert.Contains("Claims Manager", await officer.Refused(403, $"{c.Path}/proposals/{await c.Proposal()}/decide", Because));
        var decide = await c.OpenTask();
        Assert.Contains(decide.Who, new[] { "grace.wilson", "tom.fraser" });
        await c.Decide(decide.Who!);
        Assert.Equal("Approved", await c.Status());

        Assert.Equal("noah.bennett", (await c.OpenTask()).Who);
        await (await app.As("noah.bennett")).Do($"{c.Path}/payments", Payment(15_000m));
        // Owen Scott's personal limit is NZ$10,000, so only Ruby Evans qualifies.
        Assert.Equal("ruby.evans", (await c.OpenTask()).Who);
        await (await app.As("ruby.evans")).Do($"{c.Path}/payments/{await c.PaymentId()}/release", Because);
        await (await app.As("noah.bennett")).Do($"{c.Path}/payments/{await c.PaymentId()}/result", new { status = "Paid", note = "Simulated confirmation." });
        Assert.Equal("Approved", await c.Status());
        await (await app.As("noah.bennett")).Do($"{c.Path}/reconcile", Because);
        Assert.Equal("Reconciled", await c.Status());
        await officer.Do($"{c.Path}/close", new { text = "Emailed today." });
        Assert.Equal("Closed", await c.Status());
        Assert.DoesNotContain(await c.Tasks(), t => t.Status != "Done");
        Assert.True((await c.See()).GetProperty("history").GetArrayLength() >= 9);
    }

    [Theory]
    [InlineData("5000.00", "officer")]
    [InlineData("5000.01", "manager")]
    [InlineData("25000.00", "manager")]
    [InlineData("25000.01", "helen.moore")]
    [InlineData("100000.00", "helen.moore")]
    [InlineData("100000.01", "david.clark")]
    public async Task The_amount_decides_who_gets_the_decision(string amount, string expected)
    {
        var c = await (await (await Register(app)).WithEvidence()).Propose(Settlement(decimal.Parse(amount)));
        var who = (await c.OpenTask()).Who!;
        if (expected == "officer") Assert.Contains(who, new[] { "liam.walker", "ana.reid" });
        else if (expected == "manager") Assert.Contains(who, new[] { "grace.wilson", "tom.fraser" });
        else Assert.Equal(expected, who);

        string[] ladder = ["liam.walker", "grace.wilson", "helen.moore", "david.clark"];
        var needed = expected switch { "officer" => 0, "manager" => 1, "helen.moore" => 2, _ => 3 };
        foreach (var below in ladder[..needed]) await (await app.As(below)).Refused(403, $"{c.Path}/proposals/{await c.Proposal()}/decide", Because);
        await c.Decide(ladder[needed]);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("100.005")]
    [InlineData("780000.01")]
    public async Task Invalid_settlements_are_refused(string amount)
    {
        var c = await (await Register(app)).WithEvidence();
        await (await c.Officer()).Refused(422, $"{c.Path}/proposals", Settlement(decimal.Parse(amount)));
    }

    [Fact]
    public async Task Missing_evidence_goes_back_and_never_declines_by_itself()
    {
        var c = await Register(app);
        var officer = await c.Officer();
        await officer.Refused(409, $"{c.Path}/proposals", Decline(0));
        await officer.Do($"{c.Path}/evidence-request", new { followUpOn = "2099-01-05", newItems = new[] { new { name = "Photo of the pipe", whyNeeded = "Shows the source." } } });
        Assert.Equal("AwaitingEvidence", await c.Status());
        Assert.StartsWith("Follow up", (await c.OpenTask()).Title);

        var items = (await c.See()).GetProperty("evidence").EnumerateArray().ToList();
        int Item(string name) => items.First(i => i.GetProperty("name").GetString()!.Contains(name)).GetProperty("id").GetInt32();
        await officer.Do($"{c.Path}/evidence/{Item("Photographs")}", new { status = "AlternativeAccepted", note = "The inspection report shows the damage." });
        await officer.Refused(403, $"{c.Path}/evidence/{Item("estimate")}", new { status = "AlternativeAccepted", note = "x" });
        await (await app.As("grace.wilson")).Do($"{c.Path}/evidence/{Item("estimate")}", new { status = "AlternativeAccepted", note = "Assessor's valuation." });
        await c.WithEvidence();
        Assert.Equal("Review", await c.Status());
        Assert.StartsWith("Review", (await c.OpenTask()).Title);
    }

    [Fact]
    public async Task A_hold_stops_the_decision_until_the_assigned_reviewer_clears_it()
    {
        var c = await (await (await Register(app)).WithEvidence()).Propose(Settlement(3_000m));
        var officer = await c.Officer();
        await officer.Do($"{c.Path}/holds", new { reason = "InconsistentEvidence", details = "SECRET-DETAIL invoice date is before the leak." });
        Assert.Contains("independent review", await officer.Refused(409, $"{c.Path}/proposals/{await c.Proposal()}/decide", Because));
        await (await app.As("david.clark")).Refused(409, $"{c.Path}/proposals/{await c.Proposal()}/decide", Because);

        var hold = (await c.See()).GetProperty("holds")[0];
        var reviewer = User(hold.GetProperty("reviewer"));
        var other = reviewer == "grace.wilson" ? "tom.fraser" : "grace.wilson";
        var clear = $"{c.Path}/holds/{hold.GetProperty("id").GetInt32()}/clear";
        await (await app.As(other)).Refused(403, clear, new { findings = "Fine." });
        await officer.Refused(403, clear, new { findings = "Fine." });
        Assert.DoesNotContain("SECRET-DETAIL", (await c.See(other)).ToString());
        Assert.DoesNotContain("SECRET-DETAIL", (await c.See("mia.carter")).ToString());
        Assert.Contains("SECRET-DETAIL", (await c.See(reviewer)).ToString());

        await (await app.As(reviewer)).Do(clear, new { findings = "SECRET-FINDING typing error confirmed." });
        Assert.Equal("AwaitingDecision", await c.Status());
        Assert.DoesNotContain("SECRET-FINDING", (await c.See(officer.Name)).ToString());
        await c.Decide(officer.Name);
    }

    [Fact]
    public async Task A_confirmed_conflict_removes_the_person_for_good()
    {
        var c = await (await (await Register(app)).WithEvidence()).Propose(Settlement(3_000m));
        var officer = await c.Officer();
        var me = (await officer.Get("/me")).GetProperty("id").GetInt32();
        await officer.Do($"{c.Path}/holds", new { reason = "ConflictOfInterest", details = "The customer is my cousin.", conflictedEmployeeId = me });
        var hold = (await c.See()).GetProperty("holds")[0];
        var clear = $"{c.Path}/holds/{hold.GetProperty("id").GetInt32()}/clear";
        var reviewer = await app.As(User(hold.GetProperty("reviewer")));
        await reviewer.Refused(422, clear, new { findings = "Confirmed." });
        await reviewer.Do(clear, new { findings = "Confirmed.", conflictConfirmed = true });

        Assert.Equal("Review", await c.Status());
        Assert.NotEqual(officer.Name, (await c.Officer()).Name);
        await officer.Refused(403, $"{c.Path}/proposals", Settlement(3_000m));
        await c.Propose(Settlement(2_000m));
        await officer.Refused(403, $"{c.Path}/proposals/{await c.Proposal()}/decide", Because);
        await c.Decide((await c.Officer()).Name);
    }

    [Fact]
    public async Task Conflicts_of_managers_and_heads_go_one_level_up()
    {
        var c = await (await (await Register(app)).WithEvidence()).Propose(Settlement(8_000m));
        async Task<int> IdOf(string who) => (await (await app.As(who)).Get("/me")).GetProperty("id").GetInt32();
        var officer = await c.Officer();
        await officer.Do($"{c.Path}/holds", new { reason = "ConflictOfInterest", details = "Owns the building firm.", conflictedEmployeeId = await IdOf("grace.wilson") });
        Assert.Equal("helen.moore", User((await c.See()).GetProperty("holds")[0].GetProperty("reviewer")));
        await officer.Do($"{c.Path}/holds", new { reason = "ConflictOfInterest", details = "Neighbour of the customer.", conflictedEmployeeId = await IdOf("helen.moore") });
        // Helen can no longer review Grace either, so both go to the Executive Approver.
        Assert.All((await c.See()).GetProperty("holds").EnumerateArray(), h => Assert.Equal("david.clark", User(h.GetProperty("reviewer"))));
        await officer.Do($"{c.Path}/holds", new { reason = "ConflictOfInterest", details = "Director of the same firm.", conflictedEmployeeId = await IdOf("david.clark") });
        Assert.Contains((await c.See("tom.fraser")).GetProperty("holds").EnumerateArray(), h => h.GetProperty("reviewer").ValueKind == JsonValueKind.Null);
        await (await app.As("tom.fraser")).Refused(409, $"{c.Path}/proposals/{await c.Proposal()}/decide", Because);
    }

    [Fact]
    public async Task A_loss_outside_the_policy_period_starts_on_hold()
    {
        var c = await Register(app, policy: 5);
        Assert.True((await c.See()).GetProperty("onHold").GetBoolean());
        await c.WithEvidence();
        await (await c.Officer()).Refused(409, $"{c.Path}/proposals", Settlement(500m));
        await (await app.As("mia.carter")).Refused(422, "/claims", Form(loss: "2099-01-01"));
    }

    [Fact]
    public async Task Small_declines_still_need_a_manager()
    {
        var c = await (await (await Register(app)).WithEvidence()).Propose(Decline(0));
        await (await c.Officer()).Refused(403, $"{c.Path}/proposals/{await c.Proposal()}/decide", Because);
        await c.Decide("tom.fraser");
        Assert.Equal("Declined", await c.Status());
        Assert.Equal(404, await (await app.As("noah.bennett")).GetStatus(c.Path));
    }

    [Theory]
    [InlineData(false, "helen.moore")]
    [InlineData(true, "david.clark")]
    public async Task A_decline_without_an_estimate_is_assessed_before_it_is_decided(bool mayExceed, string expected)
    {
        var c = await (await (await Register(app)).WithEvidence()).Propose(Decline(null, mayExceed));
        Assert.Equal(expected, (await c.OpenTask()).Who);
        var person = await app.As(expected);
        var path = $"{c.Path}/proposals/{await c.Proposal()}";
        await person.Refused(409, path + "/decide", Because);
        await person.Do(path + "/assess", new { amount = 12_000m, note = "Based on the assessor's visit." });
        await person.Do(path + "/decide", Because);
        Assert.Equal("Declined", await c.Status());
    }

    [Fact]
    public async Task An_overturned_decline_needs_a_new_independent_decision()
    {
        var c = await (await (await (await Register(app)).WithEvidence()).Propose(Decline(8_000m))).Decide("grace.wilson");
        await (await app.As("mia.carter")).Do($"{c.Path}/reviews", new { text = "The plumber says it was sudden." });
        await (await c.Officer()).Refused(409, $"{c.Path}/close", Because);
        var review = (await c.See()).GetProperty("reviews")[0];
        Assert.Equal("tom.fraser", User(review.GetProperty("reviewer")));
        var path = $"{c.Path}/reviews/{review.GetProperty("id").GetInt32()}/complete";
        await (await app.As("grace.wilson")).Refused(403, path, new { outcome = "Reopened", reasons = "x" });
        await (await app.As("tom.fraser")).Do(path, new { outcome = "Reopened", reasons = "The new report is convincing." });
        Assert.Equal("Review", await c.Status());
        Assert.Equal(404, await (await app.As("noah.bennett")).GetStatus(c.Path));
        await c.Propose(Settlement(8_000m));
        await (await app.As("grace.wilson")).Refused(403, $"{c.Path}/proposals/{await c.Proposal()}/decide", Because);
        await c.Decide("tom.fraser");
    }

    [Fact]
    public async Task An_upheld_decline_is_closed_after_the_customer_is_told()
    {
        var c = await (await (await (await Register(app)).WithEvidence()).Propose(Decline(8_000m))).Decide("tom.fraser");
        await (await app.As("mia.carter")).Do($"{c.Path}/reviews", new { text = "I disagree." });
        await (await app.As("grace.wilson")).Do($"{c.Path}/reviews/{(await c.See()).GetProperty("reviews")[0].GetProperty("id").GetInt32()}/complete", new { outcome = "Upheld", reasons = "Same finding." });
        await (await c.Officer()).Do($"{c.Path}/close", Because);
        Assert.Equal("Closed", await c.Status());
    }

    [Fact]
    public async Task Sending_the_same_form_twice_makes_one_claim()
    {
        var mia = await app.As("mia.carter");
        var form = Form(request: Guid.NewGuid());
        var ids = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ => (await mia.Do("/claims", form))!.Value.GetProperty("id").GetInt32()));
        Assert.Single(ids.Distinct());
    }

    [Fact]
    public async Task Only_one_of_two_simultaneous_decisions_counts()
    {
        var c = await (await (await Register(app)).WithEvidence()).Propose(Settlement(9_000m));
        var path = $"/api/v1{c.Path}/proposals/{await c.Proposal()}/";
        var grace = await app.As("grace.wilson"); var tom = await app.As("tom.fraser");
        var body = JsonContent(new { text = "Both at once." });
        var results = await Task.WhenAll(grace.Client.PostAsync(path + "decide", body), tom.Client.PostAsync(path + "return", JsonContent(new { text = "Both at once." })));
        Assert.Equal([204, 409], results.Select(r => (int)r.StatusCode).Order());
    }

    static HttpContent JsonContent(object o) => System.Net.Http.Json.JsonContent.Create(o);

    [Fact]
    public async Task Tasks_can_only_be_given_to_someone_allowed_to_do_them()
    {
        var c = await (await (await Register(app)).WithEvidence()).Propose(Settlement(9_000m));
        async Task<int> IdOf(string who) => (await (await app.As(who)).Get("/me")).GetProperty("id").GetInt32();
        var task = await c.OpenTask();
        var other = task.Who == "grace.wilson" ? "tom.fraser" : "grace.wilson";
        var path = $"/tasks/{task.Id}/reassign";
        var helen = await app.As("helen.moore");
        await helen.Refused(422, path, new { employeeId = await IdOf("ana.reid"), reason = "Busy" });
        await (await app.As("ana.reid")).Refused(403, path, new { employeeId = await IdOf(other), reason = "Busy" });
        await helen.Do(path, new { employeeId = await IdOf(other), reason = "Leave" });
        Assert.Equal(other, (await c.OpenTask()).Who);
        Assert.Equal("AwaitingDecision", await c.Status());
    }

    [Fact]
    public async Task An_expired_delegation_stops_a_manager()
    {
        var c = await (await (await Register(app)).WithEvidence()).Propose(Settlement(9_000m));
        await app.Data(db => db.Delegations.Where(d => db.Employees.Any(e => e.Id == d.EmployeeId && e.Name == "Grace Wilson")).ExecuteUpdateAsync(s => s.SetProperty(d => d.ValidUntil, new DateOnly(2026, 2, 1))));
        try { Assert.Contains("delegation", await (await app.As("grace.wilson")).Refused(403, $"{c.Path}/proposals/{await c.Proposal()}/decide", Because)); }
        finally { await app.Data(db => db.Delegations.ExecuteUpdateAsync(s => s.SetProperty(d => d.ValidUntil, (DateOnly?)null))); }
    }

    [Fact]
    public async Task History_cannot_be_rewritten()
    {
        await Register(app);
        await app.Data(async db =>
        {
            await Assert.ThrowsAnyAsync<Exception>(() => db.Audit.ExecuteDeleteAsync());
            await Assert.ThrowsAnyAsync<Exception>(() => db.Audit.ExecuteUpdateAsync(s => s.SetProperty(a => a.Detail, "changed")));
        });
    }

    [Fact]
    public async Task Someone_replaced_for_independence_stays_off_the_claim()
    {
        var c = await Register(app);
        var officer = await c.Officer();
        await officer.Do($"{c.Path}/holds", new { reason = "DisputedCause", details = "Two versions of events." });
        var task = (await c.OpenTasks("Independent review")).Single();
        var (first, second) = task.Who == "grace.wilson" ? ("grace.wilson", "tom.fraser") : ("tom.fraser", "grace.wilson");
        var secondId = (await (await app.As(second)).Get("/me")).GetProperty("id").GetInt32();
        await (await app.As("helen.moore")).Do($"/tasks/{task.Id}/reassign", new { employeeId = secondId, reason = "PRIVATE-family", forIndependence = true });
        Assert.DoesNotContain("PRIVATE-", (await c.See(officer.Name)).ToString());
        Assert.DoesNotContain("PRIVATE-", (await c.See(first)).ToString());
        Assert.Contains("PRIVATE-", (await c.See("helen.moore")).ToString());
        await (await app.As(second)).Do($"{c.Path}/holds/{(await c.See()).GetProperty("holds")[0].GetProperty("id").GetInt32()}/clear", new { findings = "Settled." });
        await (await c.WithEvidence()).Propose(Settlement(6_000m));
        Assert.Equal(second, (await c.OpenTask()).Who);
        await (await app.As(first)).Refused(403, $"{c.Path}/proposals/{await c.Proposal()}/decide", Because);
        await c.Decide(second);
        await officer.Do($"{c.Path}/revise", Settlement(7_000m));
        await (await app.As(first)).Refused(403, $"{c.Path}/proposals/{await c.Proposal()}/decide", Because);
    }

    [Fact]
    public async Task Nobody_reviews_doubts_about_their_own_proposal()
    {
        var c = await (await Register(app)).WithEvidence();
        await (await app.As("grace.wilson")).Do($"{c.Path}/proposals", Settlement(6_000m));
        await (await app.As("liam.walker")).Do($"{c.Path}/holds", new { reason = "InconsistentEvidence", details = "The estimate looks wrong." });
        Assert.Equal("tom.fraser", (await c.OpenTasks("Independent review")).Single().Who);
    }

    [Fact]
    public async Task A_missing_amount_or_outcome_is_never_filled_in()
    {
        var c = await (await (await Register(app)).WithEvidence()).Propose(Decline(null));
        await (await app.As("helen.moore")).Refused(400, $"{c.Path}/proposals/{await c.Proposal()}/assess", new { note = "No amount." });
        var d = await (await (await (await Register(app)).WithEvidence()).Propose(Decline(0))).Decide("grace.wilson");
        await (await app.As("mia.carter")).Do($"{d.Path}/reviews", new { text = "I disagree." });
        await (await app.As("tom.fraser")).Refused(400, $"{d.Path}/reviews/{(await d.See()).GetProperty("reviews")[0].GetProperty("id").GetInt32()}/complete", new { reasons = "Waiting for documents." });
        Assert.Equal("Declined", await d.Status());
    }

    [Fact]
    public async Task A_replaced_officer_gets_no_more_tasks_on_the_claim()
    {
        var c = await (await (await Register(app)).WithEvidence()).Propose(Settlement(4_000m));
        var officer = (await c.Officer()).Name;
        var helen = await app.As("helen.moore");
        async Task Hand(string to, bool independence)
        {
            var id = (await (await app.As(to)).Get("/me")).GetProperty("id").GetInt32();
            var task = (await c.OpenTasks("Decide")).Single();
            if (task.Who == to) return;
            await helen.Do($"/tasks/{task.Id}/reassign", new { employeeId = id, reason = "Change.", forIndependence = independence });
        }
        await Hand(officer, false);
        await Hand("grace.wilson", true);
        Assert.NotEqual(officer, (await c.Officer()).Name);
        await c.Decide("grace.wilson");
        await (await app.As(officer)).Refused(403, $"{c.Path}/revise", Settlement(4_500m));
        await (await c.Officer()).Do($"{c.Path}/revise", Settlement(4_500m));
    }
}
