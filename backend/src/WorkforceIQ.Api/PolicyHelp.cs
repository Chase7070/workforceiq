using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace WorkforceIQ.Api;

public record HelpQuestion(string Question);
public record HelpSection(string Ref);

/// <summary>
/// The policy assistant inside a claim. Who may decide or release is worked out here by the same rules that guard the buttons, never by the model.
/// Other questions go to the assistant, a separate program on this computer. It gets the question and the job, and nothing from the claim.
/// </summary>
public class PolicyHelp(Desk desk, HttpClient http, IMemoryCache talks)
{
    Employee Me => desk.Me;

    async Task<Claim> Open(int id)
    {
        await desk.LoadStaff();
        var c = await desk.Load(id);
        return c != null && Access.CanOpen(Me, c) ? c : throw Refuse.Missing();
    }

    /// <summary>The assistant knows eight jobs. Heads and the executive read what the manager below them may read.</summary>
    static string Role(Position p) => p switch
    {
        Position.HeadOfClaims or Position.ExecutiveApprover => Words.For(Position.ClaimsManager),
        Position.HeadOfFinance => Words.For(Position.FinanceManager),
        _ => Words.For(p),
    };

    public async Task<object> Facts(int id)
    {
        var c = await Open(id);
        var me = desk.Staff.First(e => e.Id == Me.Id);
        var (claims, finance) = (AuthorityRules.IsClaims(me.Position), AuthorityRules.IsFinance(me.Position));
        var facts = new List<string>();
        var ask = new List<string>();
        string Names(Func<Employee, bool> can)
        {
            var names = desk.Staff.Where(can).OrderBy(e => e.Position).ThenBy(e => e.Name).Select(e => e.Name).ToList();
            return names.Count == 0 ? "nobody at the moment" : names.Count > 5 ? $"{string.Join(", ", names.Take(4))} and {names.Count - 4} others" : string.Join(", ", names);
        }

        if (claims && c.Status == ClaimStatus.AwaitingDecision && c.CurrentProposal is { } p)
        {
            var what = p.Kind == ProposalKind.Decline ? "The proposal to decline" : $"The proposed settlement of {Words.Money(p.Amount!.Value)}";
            facts.Add($"{what} needs at least the {Words.For(p.MinimumLevel)} level, and a written limit that covers it.");
            facts.Add($"It can be decided now by: {Names(e => ClaimRules.DecisionBlock(desk, c, p, e) == null)}.");
            facts.Add(ClaimRules.DecisionBlock(desk, c, p, me) is { } no ? $"You cannot decide it. {no.Message}" : "You can decide it.");
            ask.Add(p.Kind == ProposalKind.Decline ? "What must a decline letter to the customer say?" : "What should I check before I approve a settlement?");
        }
        if ((claims || finance) && c.CurrentApproval is { } a)
        {
            var open = c.Payments.LastOrDefault(x => x.Status == PaymentStatus.PendingReview || x is { Status: PaymentStatus.OnHold, Escalated: true });
            facts.Add($"The approved total is {Words.Money(a.Amount!.Value)}. Releasing a payment needs at least the {Words.For(AuthorityRules.MinimumForRelease(a.Amount.Value, open?.Escalated ?? false))} level.");
            if (finance && open != null)
            {
                facts.Add($"{open.Reference} can be released now by: {Names(e => PaymentRules.ReleaseBlock(desk, c, open, e) == null)}.");
                facts.Add(PaymentRules.ReleaseBlock(desk, c, open, me) is { } no ? $"You cannot release it. {no.Message}" : "You can release it.");
            }
            ask.Add("What must be checked before a claim payment is released?");
        }
        if (claims && facts.Count == 0)
        {
            var mine = me.Delegations.Where(d => d.Kind == DelegationKind.ClaimsDecision && d.ValidFrom <= desk.Today && (d.ValidUntil == null || d.ValidUntil > desk.Today)).ToList();
            facts.Add(mine.Count == 0 ? "Nothing has been proposed yet. You have no written limit for claims decisions." : $"Nothing has been proposed yet. Your own written limit is {(mine.Any(d => d.Limit == null) ? "not capped" : Words.Money(mine.Max(d => d.Limit!.Value)))}.");
        }
        if (claims && c.ActiveHolds.Any()) ask.Add("What may I do while a claim is on hold?");
        if (!finance && c.Status is ClaimStatus.Review or ClaimStatus.AwaitingEvidence) ask.Add(c.WaterDamage ? "Which documents do I need for a water damage claim?" : "Which documents do I need before I can assess a claim?");
        if (!finance) ask.Add("What may I tell the customer before a decision is made?");
        return new { Facts = facts, Questions = ask, Role = Role(me.Position), Mine = Role(me.Position) == Words.For(me.Position) };
    }

    // ---------- the assistant ----------

    string Key(int claim) => $"talk:{Me.Id}:{claim}";

    async Task<JsonElement> Call(string path, object body)
    {
        try
        {
            // The assistant needs to know the length up front, so the body is written out first.
            using var content = JsonContent.Create(body);
            await content.LoadIntoBufferAsync();
            using var reply = await http.PostAsync(path, content);
            var answer = await reply.Content.ReadFromJsonAsync<JsonElement>();
            if (reply.IsSuccessStatusCode) return answer;
            var code = answer.TryGetProperty("error", out var e) ? e.GetString() : "";
            // The page explains it. A closed conversation is opened again by the caller.
            throw new RuleException(code is "expired" or "limit" ? 410 : code == "busy" ? 409 : 503, answer.TryGetProperty("message", out var m) ? m.GetString()! : "The policy assistant could not answer.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new RuleException(503, e is TaskCanceledException ? "The policy assistant took too long. Please try again." : "The policy assistant is not running. Start it from the WorkforceIQ folder with: python3 -B demo/server.py");
        }
    }

    async Task<string> Start(int claim)
    {
        var talk = (await Call("api/open", new { role = Role(Me.Position) })).GetProperty("conversation").GetString()!;
        return talks.Set(Key(claim), talk, TimeSpan.FromHours(2));
    }

    public async Task<JsonElement> Ask(int id, HelpQuestion r)
    {
        await Open(id);
        var question = ClaimActions.Text(r.Question, "a question", 1000);
        var fresh = !talks.TryGetValue(Key(id), out string? talk);
        talk ??= await Start(id);
        try { return await Call("api/ask", new { conversation = talk, question }); }
        catch (RuleException e) when (e.Status == 410 && !fresh) { return await Call("api/ask", new { conversation = await Start(id), question }); }
    }

    /// <summary>The policy text behind an answer. The assistant only gives out sections this job may read.</summary>
    public async Task<JsonElement> Section(int id, HelpSection r)
    {
        await Open(id);
        if (!talks.TryGetValue(Key(id), out string? talk)) throw Refuse.Conflict("Ask a question first.");
        return await Call("api/section", new { conversation = talk, @ref = ClaimActions.Text(r.Ref, "a section", 40) });
    }

    public async Task Forget(int id) { await Open(id); talks.Remove(Key(id)); }
}
