using static WorkforceIQ.Tests.Case;

namespace WorkforceIQ.Tests;

[Collection("app")]
public class PaymentTests(App app)
{
    [Fact]
    public async Task Nobody_releases_a_payment_they_prepared()
    {
        var c = await Approved(app, 6_000m);
        var ruby = await app.As("ruby.evans");
        await ruby.Do($"{c.Path}/payments", Payment(6_000m));
        var release = $"{c.Path}/payments/{await c.PaymentId()}/release";
        Assert.Contains("prepared", await ruby.Refused(403, release, Because));
        await (await app.As("noah.bennett")).Refused(403, release, Because);
        await (await app.As("grace.wilson")).Refused(403, release, Because);
        Assert.Equal("owen.scott", (await c.OpenTask()).Who);
        await (await app.As("owen.scott")).Do(release, Because);
    }

    [Theory]
    [InlineData("10000.00", "owen.scott", null)]
    [InlineData("10000.01", "ruby.evans", "owen.scott")]
    [InlineData("20000.00", "ruby.evans", "owen.scott")]
    public async Task Release_follows_the_whole_total_and_personal_limits(string total, string allowed, string? refused)
    {
        var c = await Approved(app, decimal.Parse(total));
        await (await app.As("noah.bennett")).Do($"{c.Path}/payments", Payment(100m));
        var release = $"{c.Path}/payments/{await c.PaymentId()}/release";
        if (refused != null) await (await app.As(refused)).Refused(403, release, Because);
        await (await app.As(allowed)).Do(release, Because);
        await (await app.As(allowed)).Refused(409, release, Because);
    }

    [Fact]
    public async Task Instalments_cannot_exceed_the_total_and_unknown_results_stay_committed()
    {
        var c = await Approved(app, 8_000m);
        var noah = await app.As("noah.bennett");
        await c.Pay(2_000m);
        await noah.Do($"{c.Path}/payments", Payment(1_500m));
        Assert.Contains("4,500.00", await noah.Refused(409, $"{c.Path}/payments", Payment(4_500.01m)));
        var id = await c.PaymentId();
        await noah.Refused(409, $"{c.Path}/payments/{id}/result", new { status = "Paid", note = "Too early" });
        await (await app.As("ruby.evans")).Do($"{c.Path}/payments/{id}/release", Because);
        await noah.Do($"{c.Path}/payments/{id}/result", new { status = "Unknown", note = "No answer from the bank." });
        await noah.Refused(409, $"{c.Path}/payments", Payment(4_500.01m));
        await noah.Refused(409, $"{c.Path}/payments", Payment(1_500m, replaces: id));
        await noah.Refused(409, $"{c.Path}/payments/{id}/cancel", Because);
        await noah.Do($"{c.Path}/payments/{id}/result", new { status = "Failed", note = "Rejected." });
        await noah.Refused(422, $"{c.Path}/payments", Payment(1_500m));
        await noah.Do($"{c.Path}/payments", Payment(1_500m, replaces: id));
        await noah.Refused(409, $"{c.Path}/reconcile", Because);
    }

    [Fact]
    public async Task The_same_request_or_two_at_once_never_pay_twice()
    {
        var c = await Approved(app, 5_500m);
        var noah = await app.As("noah.bennett");
        var same = Payment(1_000m, request: Guid.NewGuid());
        await Task.WhenAll(noah.Do($"{c.Path}/payments", same), noah.Do($"{c.Path}/payments", same));
        Assert.Equal(1, (await c.See("noah.bennett")).GetProperty("payments").GetArrayLength());
        var codes = await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
            (int)(await noah.Client.PostAsync($"/api/v1{c.Path}/payments", System.Net.Http.Json.JsonContent.Create(Payment(4_500m)))).StatusCode));
        Assert.Equal([204, 409, 409], codes.Order());
    }

    [Fact]
    public async Task Changed_payment_details_wait_for_an_independent_check()
    {
        var c = await Approved(app, 6_000m);
        var noah = await app.As("noah.bennett");
        await noah.Do($"{c.Path}/payments", Payment(6_000m, changed: true));
        var path = $"{c.Path}/payments/{await c.PaymentId()}";
        await (await app.As("ruby.evans")).Refused(409, path + "/release", Because);
        await noah.Do(path + "/resolve", new { text = "Called the number on file, ref 88." });
        await (await app.As("ruby.evans")).Do(path + "/release", Because);
    }

    [Fact]
    public async Task An_escalated_payment_only_leaves_with_the_head_of_finance()
    {
        var c = await Approved(app, 6_000m);
        await (await app.As("noah.bennett")).Do($"{c.Path}/payments", Payment(6_000m));
        var path = $"{c.Path}/payments/{await c.PaymentId()}";
        await (await app.As("ruby.evans")).Do(path + "/escalate", new { text = "SECRET-PRESSURE to skip checks." });
        Assert.DoesNotContain("SECRET-PRESSURE", (await c.See("grace.wilson")).ToString());
        await (await app.As("ruby.evans")).Refused(403, path + "/release", Because);
        await (await app.As("noah.bennett")).Refused(409, path + "/resolve", Because);
        Assert.Equal("sarah.king", (await c.OpenTask()).Who);
        await (await app.As("sarah.king")).Do(path + "/release", Because);
    }

    [Fact]
    public async Task A_revision_stops_payment_until_it_is_approved_and_checked_again()
    {
        var c = await Approved(app, 8_000m);
        var noah = await app.As("noah.bennett");
        await noah.Do($"{c.Path}/payments", Payment(8_000m));
        var id = await c.PaymentId();
        var officer = await c.Officer();
        await officer.Refused(422, $"{c.Path}/revise", Settlement(8_000m));
        await officer.Do($"{c.Path}/revise", Settlement(7_000m));
        Assert.Equal("AwaitingDecision", await c.Status());
        await (await app.As("ruby.evans")).Refused(409, $"{c.Path}/payments/{id}/release", Because);
        await noah.Refused(409, $"{c.Path}/payments", Payment(1m));
        await c.Decide("grace.wilson");
        await (await app.As("ruby.evans")).Refused(409, $"{c.Path}/payments/{id}/release", Because);
        await noah.Refused(409, $"{c.Path}/payments/{id}/resolve", Because);
        await noah.Do($"{c.Path}/payments/{id}/cancel", Because);
        await c.Pay(7_000m);
        await noah.Do($"{c.Path}/reconcile", Because);
    }

    [Fact]
    public async Task A_revision_below_what_was_paid_is_flagged_and_never_recovered()
    {
        var c = await Approved(app, 8_000m);
        await c.Pay(8_000m);
        await (await c.Officer()).Do($"{c.Path}/revise", Settlement(6_000m));
        await c.Decide("grace.wilson");
        Assert.Contains("2,000.00", await (await app.As("noah.bennett")).Refused(409, $"{c.Path}/reconcile", Because));
        Assert.Equal(1, (await c.See("noah.bennett")).GetProperty("payments").GetArrayLength());
    }

    [Fact]
    public async Task A_hold_on_an_approved_claim_freezes_payment()
    {
        var c = await Approved(app, 6_000m);
        await (await app.As("noah.bennett")).Do($"{c.Path}/payments", Payment(6_000m));
        await (await c.Officer()).Do($"{c.Path}/holds", new { reason = "SuspectedIrregularity", details = "Second invoice." });
        await (await app.As("ruby.evans")).Refused(409, $"{c.Path}/payments/{await c.PaymentId()}/release", Because);
    }

    [Fact]
    public async Task Someone_with_an_interest_steps_back()
    {
        var c = await Approved(app, 6_000m);
        await (await app.As("noah.bennett")).Do($"{c.Path}/payments", Payment(6_000m));
        await (await app.As("ruby.evans")).Do($"{c.Path}/declare-interest");
        await (await app.As("ruby.evans")).Refused(403, $"{c.Path}/payments/{await c.PaymentId()}/release", Because);
        Assert.Equal("owen.scott", (await c.OpenTask()).Who);
    }

    [Fact]
    public async Task A_high_total_is_checked_by_a_manager_and_then_released_by_the_head()
    {
        var c = await Approved(app, 20_000.01m);
        await (await app.As("noah.bennett")).Do($"{c.Path}/payments", Payment(2_000m));
        var path = $"{c.Path}/payments/{await c.PaymentId()}";
        Assert.Contains((await c.OpenTasks("Check and release")).Single().Who, new[] { "ruby.evans", "owen.scott" });
        await (await app.As("ruby.evans")).Refused(403, path + "/release", Because);
        await (await app.As("sarah.king")).Refused(409, path + "/release", Because);
        await (await app.As("ruby.evans")).Do(path + "/escalate", new { text = "Checked. Above my limit." });
        Assert.Equal("sarah.king", (await c.OpenTasks("Check and release")).Single().Who);
        await (await app.As("sarah.king")).Do(path + "/release", Because);
    }

    [Fact]
    public async Task Cancelling_does_not_shake_off_the_head_of_finance()
    {
        var c = await Approved(app, 6_000m);
        var noah = await app.As("noah.bennett");
        await noah.Do($"{c.Path}/payments", Payment(6_000m));
        var first = $"{c.Path}/payments/{await c.PaymentId()}";
        await (await app.As("ruby.evans")).Do(first + "/escalate", new { text = "UNUSUAL-PAYEE" });
        await noah.Refused(403, first + "/cancel", Because);
        await (await app.As("sarah.king")).Do(first + "/cancel", Because);
        await noah.Do($"{c.Path}/payments", Payment(6_000m, changed: true));
        var second = $"{c.Path}/payments/{await c.PaymentId()}";
        await (await app.As("ruby.evans")).Refused(409, second + "/release", Because);
        await noah.Do(second + "/resolve", new { text = "Called the number on file." });
        await (await app.As("ruby.evans")).Refused(403, second + "/release", Because);
        await (await app.As("sarah.king")).Refused(409, second + "/release", Because);
        Assert.Contains((await c.OpenTasks("Check and release")).Single().Who, new[] { "ruby.evans", "owen.scott" });
        await (await app.As("ruby.evans")).Do(second + "/escalate", new { text = "New one checked." });
        Assert.Contains("UNUSUAL-PAYEE", (await c.LastPayment()).ToString());
        await (await app.As("sarah.king")).Do(second + "/release", Because);
    }

    [Fact]
    public async Task A_revision_keeps_the_reason_for_escalation()
    {
        var c = await Approved(app, 6_000m);
        var noah = await app.As("noah.bennett");
        await noah.Do($"{c.Path}/payments", Payment(6_000m));
        var path = $"{c.Path}/payments/{await c.PaymentId()}";
        await (await app.As("ruby.evans")).Do(path + "/escalate", new { text = "UNUSUAL-PAYEE" });
        await (await c.Officer()).Do($"{c.Path}/revise", Settlement(7_000m));
        await c.Decide("grace.wilson");
        await (await app.As("sarah.king")).Refused(409, path + "/release", Because);
        await noah.Do(path + "/resolve", Because);
        Assert.Contains("UNUSUAL-PAYEE", (await c.LastPayment()).GetProperty("escalationReason").GetString());
        await (await app.As("sarah.king")).Do(path + "/release", Because);
    }

    [Fact]
    public async Task Money_already_sent_cannot_be_declined_away()
    {
        var c = await Approved(app, 6_000m);
        var noah = await app.As("noah.bennett");
        await noah.Do($"{c.Path}/payments", Payment(6_000m));
        var path = $"{c.Path}/payments/{await c.PaymentId()}";
        await (await app.As("ruby.evans")).Do(path + "/release", Because);
        await noah.Do(path + "/result", new { status = "Unknown", note = "No answer." });
        var officer = await c.Officer();
        await officer.Do($"{c.Path}/revise", Settlement(5_500m));
        await (await app.As("grace.wilson")).Do($"{c.Path}/proposals/{await c.Proposal()}/return", Because);
        await officer.Refused(409, $"{c.Path}/proposals", Decline(6_000m));
        Assert.Equal("noah.bennett", (await c.OpenTasks("Confirm the result")).Single().Who);
        await noah.Do(path + "/result", new { status = "Paid", note = "Arrived." });
        await officer.Refused(409, $"{c.Path}/proposals", Decline(6_000m));
        await officer.Do($"{c.Path}/proposals", Settlement(6_000m));
    }

    [Fact]
    public async Task A_new_estimate_alone_stops_payment()
    {
        var c = await Approved(app, 6_000m);
        await (await app.As("noah.bennett")).Do($"{c.Path}/payments", Payment(6_000m));
        await (await c.Officer()).Do($"{c.Path}/revise", new { kind = "Settlement", amount = 6_000m, repairEstimate = 9_000m, reasons = "New estimate.", payeeReference = "PAYEE-1001" });
        await (await app.As("ruby.evans")).Refused(409, $"{c.Path}/payments/{await c.PaymentId()}/release", Because);
    }

    [Fact]
    public async Task Claims_never_reads_finance_notes()
    {
        var c = await Approved(app, 6_000m);
        var noah = await app.As("noah.bennett");
        await noah.Do($"{c.Path}/payments", Payment(6_000m, changed: true));
        var path = $"{c.Path}/payments/{await c.PaymentId()}";
        await noah.Do(path + "/resolve", new { text = "PRIVATE-verify" });
        await (await app.As("ruby.evans")).Do(path + "/release", new { text = "PRIVATE-release" });
        await noah.Do(path + "/result", new { status = "Failed", note = "PRIVATE-result" });
        await noah.Do($"{c.Path}/payments", new { requestId = Guid.NewGuid(), amount = 6_000m, payeeDetailsChanged = false, replacesId = int.Parse(path.Split('/')[^1]), causeResolved = "PRIVATE-cause" });
        await noah.Do($"{c.Path}/payments/{await c.PaymentId()}/cancel", new { text = "PRIVATE-cancel" });
        foreach (var who in new[] { "liam.walker", "grace.wilson", "helen.moore", "mia.carter" }) Assert.DoesNotContain("PRIVATE-", (await c.See(who)).ToString());
        foreach (var note in new[] { "verify", "result", "cause", "cancel" }) Assert.Contains("PRIVATE-" + note, (await c.See("ruby.evans")).GetProperty("history").ToString());
    }

    [Fact]
    public async Task Every_held_payment_task_goes_to_someone_who_can_act()
    {
        var c = await Approved(app, 6_000m);
        await (await app.As("noah.bennett")).Do($"{c.Path}/payments", Payment(6_000m));
        var path = $"{c.Path}/payments/{await c.PaymentId()}";
        await (await app.As("ruby.evans")).Do(path + "/escalate", Because);
        await (await c.Officer()).Do($"{c.Path}/revise", Settlement(7_000m));
        await c.Decide("grace.wilson");
        Assert.Equal("noah.bennett", (await c.OpenTasks("Resolve held")).Single().Who);
        Assert.False((await c.See("sarah.king")).GetProperty("payments")[0].GetProperty("canResolve").GetProperty("allowed").GetBoolean());
        Assert.True((await c.See("noah.bennett")).GetProperty("payments")[0].GetProperty("canResolve").GetProperty("allowed").GetBoolean());
        Assert.Contains("new total is approved", (await c.LastPayment()).GetProperty("holdReason").GetString());
        // The held payment is now more than the new total, so only the Head of Finance can move it on.
        await (await c.Officer()).Do($"{c.Path}/revise", Settlement(5_500m));
        await c.Decide("grace.wilson");
        Assert.Equal("sarah.king", (await c.OpenTasks("Resolve held")).Single().Who);
        await (await app.As("sarah.king")).Do(path + "/cancel", Because);
        Assert.Equal("noah.bennett", (await c.OpenTasks("Prepare payment")).Single().Who);
    }

    [Fact]
    public async Task A_manager_takes_the_work_when_the_finance_officer_steps_back()
    {
        var c = await Approved(app, 6_000m);
        await (await app.As("noah.bennett")).Do($"{c.Path}/declare-interest");
        var managers = new[] { "ruby.evans", "owen.scott" };
        var preparer = (await c.OpenTasks("Prepare payment")).Single().Who!;
        Assert.Contains(preparer, managers);
        await (await app.As(preparer)).Do($"{c.Path}/payments", Payment(6_000m));
        var path = $"{c.Path}/payments/{await c.PaymentId()}";
        await (await app.As(preparer)).Refused(403, path + "/release", Because);
        var releaser = (await c.OpenTasks("Check and release")).Single().Who!;
        Assert.NotEqual(preparer, releaser);
        await (await app.As(releaser)).Do(path + "/release", Because);
        await (await app.As((await c.OpenTasks("Confirm the result")).Single().Who!)).Do(path + "/result", new { status = "Paid", note = "Arrived." });
        await (await app.As((await c.OpenTasks("Reconcile")).Single().Who!)).Do($"{c.Path}/reconcile", Because);
        Assert.Equal("Reconciled", await c.Status());
    }
}
