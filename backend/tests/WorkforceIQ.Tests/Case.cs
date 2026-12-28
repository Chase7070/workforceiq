using System.Text.Json;

namespace WorkforceIQ.Tests;

/// <summary>One claim, and short words for moving it along.</summary>
public class Case(App app, int id)
{
    public int Id => id;
    public string Path => $"/claims/{id}";

    public static object Form(int policy = 1, string loss = "2026-12-20", Guid? request = null) => new
    {
        requestId = request ?? Guid.NewGuid(), policyId = policy, lossDate = loss, whatHappened = "Water came through the kitchen ceiling.", affectedAreas = "Kitchen",
        waterDamage = true, plumberAttended = true, contactChannel = "Email",
    };

    public static async Task<Case> Register(App app, int policy = 1, string loss = "2026-12-20") =>
        new(app, (await (await app.As("mia.carter")).Do("/claims", Form(policy, loss)))!.Value.GetProperty("id").GetInt32());

    public async Task<JsonElement> See(string who = "david.clark") => await (await app.As(who)).Get(Path);
    public async Task<string> Status() => (await See()).GetProperty("status").GetString()!;
    public static string User(JsonElement person) => person.GetProperty("name").GetString()!.ToLowerInvariant().Replace(' ', '.');
    public async Task<Person> Officer() => await app.As(User((await See()).GetProperty("officer")));

    public async Task<int> Proposal() => (await See()).GetProperty("proposals")[0].GetProperty("id").GetInt32();
    public async Task<JsonElement> LastPayment() => (await See("sarah.king")).GetProperty("payments").EnumerateArray().Last();
    public async Task<int> PaymentId() => (await LastPayment()).GetProperty("id").GetInt32();
    public async Task<string> PaymentStatus() => (await LastPayment()).GetProperty("status").GetString()!;

    public async Task<List<(string Title, string Status, string? Who, int Id)>> Tasks() => (await See()).GetProperty("tasks").EnumerateArray()
        .Select(t => (t.GetProperty("title").GetString()!, t.GetProperty("status").GetString()!, t.GetProperty("assignee").ValueKind == JsonValueKind.Null ? null : User(t.GetProperty("assignee")), t.GetProperty("id").GetInt32())).ToList();
    public async Task<(string Title, string Status, string? Who, int Id)> OpenTask() => Assert.Single(await Tasks(), t => t.Status == "Open");

    public async Task<List<(string Title, string Status, string? Who, int Id)>> OpenTasks(string title) => (await Tasks()).Where(t => t.Status == "Open" && t.Title.StartsWith(title)).ToList();

    public async Task<Case> WithEvidence()
    {
        var officer = await Officer();
        foreach (var e in (await See()).GetProperty("evidence").EnumerateArray().Where(e => e.GetProperty("status").GetString() == "Outstanding"))
            await officer.Do($"{Path}/evidence/{e.GetProperty("id").GetInt32()}", new { status = "Received", note = "Received by upload." });
        return this;
    }

    public static object Settlement(decimal amount, string payee = "PAYEE-1001") => new { kind = "Settlement", amount, mayExceedTopBand = false, reasons = "Matches the estimate less the excess.", payeeReference = payee };
    public static object Decline(decimal? assessed, bool mayExceed = false) => new { kind = "Decline", amount = assessed, mayExceedTopBand = mayExceed, reasons = "Gradual damage is not covered." };
    public static readonly object Because = new { text = "Checked and recorded." };

    public async Task<Case> Propose(object proposal) { await (await Officer()).Do($"{Path}/proposals", proposal); return this; }
    public async Task<Case> Decide(string who) { await (await app.As(who)).Do($"{Path}/proposals/{await Proposal()}/decide", Because); return this; }

    /// <summary>A claim Finance can pay.</summary>
    public static async Task<Case> Approved(App app, decimal amount, string by = "grace.wilson") =>
        await (await (await (await Register(app)).WithEvidence()).Propose(Settlement(amount))).Decide(by);

    public static object Payment(decimal amount, bool changed = false, int? replaces = null, Guid? request = null) =>
        new { requestId = request ?? Guid.NewGuid(), amount, payeeDetailsChanged = changed, replacesId = replaces, causeResolved = replaces == null ? null : "The bank corrected its record." };

    public async Task Pay(decimal amount, string releasedBy = "ruby.evans")
    {
        var noah = await app.As("noah.bennett");
        await noah.Do($"{Path}/payments", Payment(amount));
        await (await app.As(releasedBy)).Do($"{Path}/payments/{await PaymentId()}/release", Because);
        await noah.Do($"{Path}/payments/{await PaymentId()}/result", new { status = "Paid", note = "Simulated confirmation." });
    }
}
