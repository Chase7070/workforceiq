using System.Net;
using System.Text;
using System.Text.Json;

namespace WorkforceIQ.Tests;

[Collection("app")]
public class HelpTests(App app)
{
    static async Task<string> Facts(Person p, Case c) => string.Join("\n", (await p.Get(c.Path + "/help")).GetProperty("facts").EnumerateArray().Select(f => f.GetString()));

    [Fact]
    public async Task Who_may_decide_comes_from_the_rules()
    {
        var c = await (await (await Case.Register(app)).WithEvidence()).Propose(Case.Settlement(15_000m));
        var officer = await Facts(await c.Officer(), c);
        Assert.Contains("The proposed settlement of NZ$15,000.00 needs at least the Claims Manager level", officer);
        Assert.Contains("You cannot decide it.", officer);
        Assert.Contains("You can decide it.", await Facts(await app.As("grace.wilson"), c));

        await c.Decide("grace.wilson");
        var noah = await app.As("noah.bennett");
        await noah.Do(c.Path + "/payments", Case.Payment(15_000m));
        Assert.Contains("You cannot release it.", await Facts(noah, c));
        Assert.Contains("You can release it.", await Facts(await app.As("ruby.evans"), c));
        // Customer Service sees the claim, but no amounts or approvals.
        Assert.Equal("", await Facts(await app.As("mia.carter"), c));
        Assert.Equal(404, await (await app.As("priya.shah")).GetStatus(c.Path + "/help"));
        await (await app.As("priya.shah")).Refused(404, c.Path + "/help", new { question = "Who decides?" });
    }

    [Fact]
    public async Task The_assistant_gets_the_job_from_the_sign_in_and_nothing_from_the_claim()
    {
        var c = await Case.Register(app);
        var helen = await app.As("helen.moore");
        Assert.Contains("is not running", await helen.Refused(503, c.Path + "/help", new { question = "What is a hold?" }));

        var heard = new List<string>();
        var opened = 0;
        using var fake = new HttpListener();
        fake.Prefixes.Add("http://127.0.0.1:18765/");
        fake.Start();
        var serving = Task.Run(async () =>
        {
            while (fake.IsListening)
            {
                HttpListenerContext call;
                try { call = await fake.GetContextAsync(); } catch { return; }
                var body = await new StreamReader(call.Request.InputStream).ReadToEndAsync();
                Assert.True(call.Request.ContentLength64 > 0);
                heard.Add(call.Request.Url!.AbsolutePath + " " + body);
                var expired = body.Contains("talk-1") && heard.Count > 3;
                var reply = call.Request.Url.AbsolutePath == "/api/open" ? new { conversation = $"talk-{++opened}" } : expired ? (object)new { error = "expired", message = "Gone." } : new { status = "answered", conclusion = "Wait.", next_step = "", sources = Array.Empty<object>(), unverified = Array.Empty<string>() };
                call.Response.StatusCode = expired ? 404 : 200;
                call.Response.ContentType = "application/json";
                await call.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(reply)));
                call.Response.Close();
            }
        });
        Assert.Equal("Wait.", (await helen.Do(c.Path + "/help", new { question = "What is a hold?" }))!.Value.GetProperty("conclusion").GetString());
        await helen.Do(c.Path + "/help", new { question = "And then?" });
        // The assistant restarted, so a new conversation is opened without the person noticing.
        Assert.Equal("Wait.", (await helen.Do(c.Path + "/help", new { question = "Still there?" }))!.Value.GetProperty("conclusion").GetString());
        fake.Stop();
        await serving;

        Assert.Equal("/api/open {\"role\":\"Claims Manager\"}", heard[0]);
        Assert.Equal(2, opened);
        Assert.DoesNotContain(heard, h => h.Contains("CLM-") || h.Contains("Turner") || h.Contains("HSE-"));
    }
}
