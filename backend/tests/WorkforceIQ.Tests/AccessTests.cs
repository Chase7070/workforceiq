using System.Net.Http.Json;
using static WorkforceIQ.Tests.Case;

namespace WorkforceIQ.Tests;

[Collection("app")]
public class AccessTests(App app)
{
    static readonly string[] Actions = ["evidence-request", "holds", "proposals", "revise", "reviews", "close", "reconcile", "payments", "evidence/1", "holds/1/clear",
        "proposals/1/decide", "proposals/1/assess", "proposals/1/return", "reviews/1/complete", "payments/1/release", "payments/1/cancel", "payments/1/resolve", "payments/1/escalate", "payments/1/result", "declare-interest"];

    [Fact]
    public async Task Without_signing_in_nothing_opens()
    {
        var c = await Register(app);
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-WorkforceIQ", "1");
        foreach (var path in new[] { "/me", "/tasks", "/claims", "/policies", "/people", c.Path }) Assert.Equal(401, (int)(await client.GetAsync("/api/v1" + path)).StatusCode);
        foreach (var action in Actions) Assert.Equal(401, await Post(client, $"{c.Path}/{action}", BodyFor(action)));
        Assert.Equal(401, await Post(client, "/claims", Form()));
    }

    /// <summary>One body with every field any action needs, so a refusal is about access and not about the form.</summary>
    static object BodyFor(string action) => action.StartsWith("evidence/") ? new { status = "Received", note = "x" } : Everything;
    static readonly object Everything = new
    {
        text = "x", reason = "DisputedCause", details = "x", followUpOn = "2099-01-01", kind = "Settlement", amount = 100, mayExceedTopBand = false, reasons = "x", payeeReference = "P", status = "Paid", note = "x",
        findings = "x", outcome = "Upheld", requestId = Guid.NewGuid(), payeeDetailsChanged = false,
    };

    static async Task<int> Post(HttpClient client, string path, object body) => (int)(await client.PostAsJsonAsync("/api/v1" + path, body)).StatusCode;

    [Fact]
    public async Task Claims_that_are_not_approved_do_not_exist_for_finance_or_the_administrator()
    {
        var c = await Register(app);
        foreach (var who in new[] { "noah.bennett", "ruby.evans", "sarah.king", "alex.young" })
        {
            var person = await app.As(who);
            Assert.Equal(404, await person.GetStatus(c.Path));
            foreach (var action in Actions) Assert.Equal(404, await Post(person.Client, $"{c.Path}/{action}", BodyFor(action)));
        }
        Assert.Equal(403, await (await app.As("alex.young")).GetStatus("/claims"));
        Assert.DoesNotContain((await (await app.As("noah.bennett")).Get("/claims?search=" + (await c.See()).GetProperty("reference").GetString())).GetProperty("rows").EnumerateArray(), _ => true);
    }

    [Fact]
    public async Task Customer_service_and_finance_only_get_their_part()
    {
        var c = await Approved(app, 6_000m);
        await (await app.As("noah.bennett")).Do($"{c.Path}/payments", Payment(6_000m));
        var service = await c.See("mia.carter");
        foreach (var hidden in new[] { "proposals", "holds", "payments", "approval" }) Assert.Equal(System.Text.Json.JsonValueKind.Null, service.GetProperty(hidden).ValueKind);
        Assert.DoesNotContain("6,000", service.ToString());
        var finance = await c.See("noah.bennett");
        foreach (var hidden in new[] { "proposals", "holds", "evidence", "report" }) Assert.Equal(System.Text.Json.JsonValueKind.Null, finance.GetProperty(hidden).ValueKind);
        await (await app.As("mia.carter")).Refused(403, $"{c.Path}/payments", Payment(1m));
        await (await app.As("ana.reid")).Refused(403, $"{c.Path}/payments", Payment(1m));
        await (await app.As("noah.bennett")).Refused(403, "/claims", Form());
    }

    [Fact]
    public async Task An_officer_cannot_work_on_a_colleagues_claim()
    {
        var c = await Register(app);
        var other = await app.As((await c.Officer()).Name == "liam.walker" ? "ana.reid" : "liam.walker");
        await other.Refused(403, $"{c.Path}/evidence-request", new { followUpOn = "2099-01-01" });
        await other.Refused(403, $"{c.Path}/proposals", Settlement(10m));
    }

    [Fact]
    public async Task Part_numbers_from_another_claim_are_refused()
    {
        var a = await (await (await Register(app)).WithEvidence()).Propose(Settlement(9_000m));
        var b = await (await (await Register(app)).WithEvidence()).Propose(Settlement(9_000m));
        await (await app.As("grace.wilson")).Refused(404, $"{a.Path}/proposals/{await b.Proposal()}/decide", Because);
    }

    [Fact]
    public async Task Switching_access_off_ends_the_session_and_hands_work_on()
    {
        var alex = await app.As("alex.young");
        var ana = await app.SignIn("ana.reid");
        int Id(System.Text.Json.JsonElement list, string name) => list.EnumerateArray().First(p => p.GetProperty("name").GetString() == name).GetProperty("employeeId").GetInt32();
        var people = await alex.Get("/people");
        await alex.Refused(409, $"/people/{Id(people, "Alex Young")}/access", new { enabled = false });
        await (await app.As("grace.wilson")).Refused(403, $"/people/{Id(people, "Ana Reid")}/access", new { enabled = false });
        await alex.Do($"/people/{Id(people, "Ana Reid")}/access", new { enabled = false });
        try
        {
            Assert.Equal(401, await ana.GetStatus("/me"));
            Assert.Equal(401, await Post(ana.Client, "/auth/login", new { email = "ana.reid@workforceiq.example", password = App.Password }));
            Assert.Equal("liam.walker", (await (await Register(app)).Officer()).Name);
        }
        finally { await alex.Do($"/people/{Id(people, "Ana Reid")}/access", new { enabled = true }); app.Forget("ana.reid"); }
    }

    [Fact]
    public async Task Signing_out_ends_copied_sessions_too()
    {
        var mia = await app.SignIn("mia.carter");
        app.Forget("mia.carter");
        await mia.Do("/auth/logout");
        Assert.Equal(401, await mia.GetStatus("/me"));
    }

    [Fact]
    public async Task Changes_need_the_page_header_and_a_valid_form()
    {
        var plain = app.CreateClient();
        Assert.Equal(403, await Post(plain, "/auth/login", new { email = "mia.carter@workforceiq.example", password = App.Password }));
        var mia = await app.SignIn("mia.carter");
        Assert.Equal(400, await Post(mia.Client, "/claims", new { policyId = "abc" }));
        Assert.Equal(401, await Post(mia.Client, "/auth/login", new { email = "nobody@workforceiq.example", password = "x" }));
    }
}
