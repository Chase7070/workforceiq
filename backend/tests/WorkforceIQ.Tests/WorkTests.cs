using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkforceIQ.Api;

namespace WorkforceIQ.Tests;

public class WorkRuleTests
{
    static readonly DateOnly Monday = new(2026, 12, 7);
    static Slot S(string a, string b) => new(TimeOnly.Parse(a), TimeOnly.Parse(b));

    [Fact]
    public void Only_working_time_is_deducted_and_only_once()
    {
        Assert.Equal(8, WorkRules.Available(Monday, []));
        Assert.Equal(7, WorkRules.Available(Monday, [S("12:00", "13:30")]));
        Assert.Equal(6, WorkRules.Available(Monday, [S("09:00", "11:00"), S("10:00", "11:00")]));
        Assert.Equal(8, WorkRules.Available(Monday, [S("17:00", "19:00")]));
        Assert.Equal(0, WorkRules.Available(Monday, [S("07:00", "18:00")]));
        Assert.Equal(0, WorkRules.Available(Monday.AddDays(-1), []));
        Assert.True(WorkRules.Clash([S("09:00", "11:00"), S("10:00", "12:00")]));
        Assert.False(WorkRules.Clash([S("09:00", "10:00"), S("10:00", "12:00")]));
    }

    [Fact]
    public void Work_is_too_much_only_when_it_no_longer_fits_by_its_day()
    {
        var plan = WorkRules.Plan(Monday, 5, _ => [], [new(Monday, 6), new(Monday.AddDays(1), 10)], 0);
        Assert.All(plan, d => Assert.Equal(0, d.Short));
        plan = WorkRules.Plan(Monday, 5, _ => [], [new(Monday, 6), new(Monday.AddDays(1), 11)], 0);
        Assert.Equal([0m, 1m, 0m, 0m, 0m], plan.Select(d => d.Short));
        // Due on Saturday means done by Friday. Overdue work counts on the first day.
        plan = WorkRules.Plan(Monday, 5, _ => [], [new(Monday.AddDays(5), 41), new(Monday.AddDays(-3), 1)], 0);
        Assert.Equal((1m, 41m, 2m), (plan[0].Due, plan[4].Due, plan[4].Short));
        // A big task due on the sixth working day shows before it is too late: 50 hours do not fit in six days.
        plan = WorkRules.Plan(Monday, 10, _ => [], [new(Monday.AddDays(7), 50)], 0);
        Assert.Equal((10, 2m), (plan.Count, plan[5].Short));
        Assert.Equal(4, WorkRules.Plan(Monday, 5, _ => [], [new(Monday.AddDays(-9), 12)], 0)[0].Short);
        Assert.Equal(3, WorkRules.Plan(Monday, 5, _ => [], [], 5)[0].Available);
        Assert.Equal(Monday, WorkRules.Plan(Monday.AddDays(-2), 5, _ => [], [], 0)[0].Date);
    }

    [Fact]
    public void Extra_hours_start_after_eight_and_on_the_whole_weekend()
    {
        Assert.Equal(0, WorkRules.Extra(Monday, 480));
        Assert.Equal(1.5m, WorkRules.Extra(Monday, 570));
        Assert.Equal(2, WorkRules.Extra(Monday.AddDays(-1), 120));
    }
}

[Collection("app")]
public class WorkTests(App app)
{
    static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Pacific/Auckland"));
    static readonly object Ok = new { };

    async Task<(Case Case, Person Officer, int Task)> Assigned()
    {
        var c = await Case.Register(app);
        return (c, await c.Officer(), (await c.OpenTask()).Id);
    }

    static object Concern(int task) => new { taskId = task, kind = "TooMuchWork", details = "Three claims are due on one day.", proposedChange = "Two more days." };
    static object Answer(string outcome, object? dueOn = null, int? employeeId = null) => new { outcome, response = "Agreed after looking at the week.", dueOn, employeeId };
    async Task<JsonElement> LastConcern(Person p) => (await p.Get("/week")).GetProperty("concerns")[0];
    static int Id(JsonElement e) => e.GetProperty("id").GetInt32();

    [Fact]
    public async Task A_concern_goes_to_the_manager_and_moves_the_due_day()
    {
        var (c, officer, task) = await Assigned();
        await officer.Do("/concerns", Concern(task));
        await officer.Refused(409, "/concerns", Concern(task));
        var id = Id(await LastConcern(officer));
        var other = officer.Name == "liam.walker" ? "ana.reid" : "liam.walker";
        foreach (var who in new[] { "tom.fraser", "helen.moore", other, "sarah.king" }) await (await app.As(who)).Refused(404, $"/concerns/{id}/answer", Answer("NoChange"));
        Assert.DoesNotContain("Three claims are due", (await (await app.As("helen.moore")).Get("/team")).ToString());
        var grace = await app.As("grace.wilson");
        Assert.True((await grace.Get("/tasks")).GetProperty("requests").GetInt32() > 0);
        await grace.Refused(422, $"/concerns/{id}/answer", Answer("Rescheduled"));
        await grace.Refused(422, $"/concerns/{id}/answer", Answer("Rescheduled", Today));
        var due = Today.AddDays(9);
        await grace.Do($"/concerns/{id}/answer", Answer("Rescheduled", due));
        await grace.Refused(409, $"/concerns/{id}/answer", Answer("NoChange"));
        Assert.Equal("Answered", (await LastConcern(officer)).GetProperty("status").GetString());
        // The agreed day stays when the claim changes.
        await c.WithEvidence();
        await app.Data(async db => Assert.Equal(Desk.EndOf(due), (await db.Tasks.FirstAsync(t => t.Id == task)).DueAt));
    }

    [Fact]
    public async Task A_concern_far_ahead_still_shows_the_work_due_by_then()
    {
        var c = await Case.Register(app);
        var officer = await c.Officer();
        var task = Id((await officer.Get("/week")).GetProperty("tasks").EnumerateArray().Last(t => t.GetProperty("claimId").GetInt32() == c.Id));
        await app.Data(db => db.Tasks.Where(t => t.Id == task).ExecuteUpdateAsync(s => s.SetProperty(t => t.DueAt, DateTimeOffset.UtcNow.AddDays(40)).SetProperty(t => t.DueAgreed, true).SetProperty(t => t.RemainingHours, 500)));
        await officer.Do("/concerns", Concern(task));
        var concern = await LastConcern(officer);
        Assert.True(concern.GetProperty("hoursNeeded").GetDecimal() >= 500);
        Assert.True(concern.GetProperty("hoursAvailable").GetDecimal() > 100);
        await app.Data(db => db.Tasks.Where(t => t.Id == task).ExecuteUpdateAsync(s => s.SetProperty(t => t.RemainingHours, 1)));
    }

    [Fact]
    public async Task A_concern_can_move_the_task_to_someone_else()
    {
        var (c, officer, task) = await Assigned();
        await officer.Do("/concerns", Concern(task));
        var id = Id(await LastConcern(officer));
        var grace = await app.As("grace.wilson");
        var options = (await grace.Get("/team")).GetProperty("options").GetProperty(id.ToString()).GetProperty("people").GetProperty("people");
        var to = Assert.Single(options.EnumerateArray());
        await grace.Refused(422, $"/concerns/{id}/answer", Answer("Reassigned", null, 7));
        await grace.Do($"/concerns/{id}/answer", Answer("Reassigned", null, Id(to)));
        Assert.Equal(Case.User(to), (await c.OpenTask()).Who);
        // Other managers can read the history of the claim, but not that a concern was behind it.
        Assert.DoesNotContain("concern", (await (await app.As("tom.fraser")).Get(c.Path)).ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.False((await LastConcern(officer)).GetProperty("canAppeal").GetBoolean());
    }

    [Fact]
    public async Task A_second_look_goes_one_level_higher_and_only_once()
    {
        var (_, officer, task) = await Assigned();
        await officer.Do("/concerns", Concern(task));
        var first = Id(await LastConcern(officer));
        var needed = (await LastConcern(officer)).GetProperty("hoursNeeded").GetDecimal();
        await officer.Refused(409, $"/concerns/{first}/appeal", new { reason = "x" });
        await (await app.As("grace.wilson")).Do($"/concerns/{first}/answer", Answer("NoChange"));
        await officer.Do($"/tasks/{task}/remaining", new { hours = 9 });
        await officer.Do($"/concerns/{first}/appeal", new { reason = "The hours still do not fit." });
        await officer.Refused(409, $"/concerns/{first}/appeal", new { reason = "Again." });
        var second = await LastConcern(officer);
        // The second manager sees the hours of now, not of the first request.
        Assert.Equal(needed + 6, second.GetProperty("hoursNeeded").GetDecimal());
        Assert.Equal("Helen Moore", second.GetProperty("waitingFor").GetString());
        await (await app.As("grace.wilson")).Refused(404, $"/concerns/{Id(second)}/answer", Answer("NoChange"));
        var helen = await app.As("helen.moore");
        Assert.Contains("still do not fit", (await helen.Get("/team")).GetProperty("concerns").ToString());
        await helen.Do($"/concerns/{Id(second)}/answer", Answer("Rescheduled", Today.AddDays(12)));
        await officer.Refused(409, $"/concerns/{Id(second)}/appeal", new { reason = "x" });
    }

    [Fact]
    public async Task Too_many_hours_are_flagged_to_the_person_and_the_manager()
    {
        var (_, officer, task) = await Assigned();
        await officer.Do($"/tasks/{task}/remaining", new { hours = 90 });
        Assert.NotEqual(JsonValueKind.Null, (await officer.Get("/tasks")).GetProperty("overload").ValueKind);
        var row = (await (await app.As("grace.wilson")).Get("/team")).GetProperty("people").EnumerateArray().First(p => Case.User(p) == officer.Name);
        Assert.Contains(row.GetProperty("plan").EnumerateArray(), d => d.GetProperty("short").GetDecimal() > 0);
        // The next claim goes to the person with fewer hours left.
        var (_, next, _) = await Assigned();
        Assert.NotEqual(officer.Name, next.Name);
        await officer.Do($"/tasks/{task}/remaining", new { hours = 1 });
        await officer.Refused(422, $"/tasks/{task}/remaining", new { hours = -1 });
        await next.Refused(422, $"/tasks/{task}/remaining", new { hours = 1 });
    }

    [Fact]
    public async Task Managers_see_hours_but_not_why_someone_is_away()
    {
        var ana = await app.As("ana.reid");
        var day = CostRules.NextWorkday(Today);
        object Leave(string finish) => new { kind = "Leave", title = "Private appointment", date = day, start = "08:30:00", finish };
        await ana.Do("/commitments", Leave("12:30:00"));
        await ana.Refused(409, "/commitments", Leave("12:30:00"));
        await ana.Refused(422, "/commitments", Leave("08:00:00"));
        var team = await (await app.As("grace.wilson")).Get("/team");
        Assert.DoesNotContain("Private appointment", team.ToString());
        Assert.DoesNotContain("Leave", team.ToString());
        var mine = (await ana.Get("/week")).GetProperty("commitments")[0];
        await (await app.As("liam.walker")).Refused(404, $"/commitments/{Id(mine)}/cancel", Ok);
        await ana.Do($"/commitments/{Id(mine)}/cancel", Ok);
        foreach (var who in new[] { "ana.reid", "mia.carter", "noah.bennett" }) Assert.Equal(403, await (await app.As(who)).GetStatus("/team"));
    }

    [Fact]
    public async Task Overtime_is_approved_before_the_work_and_hours_worked_always_stay()
    {
        var noah = await app.As("noah.bennett");
        var day = CostRules.NextWorkday(Today);
        object Ask(object date, decimal hours = 2) => new { date, hours, reason = "Month end.", alternatives = "Moving two payments was not possible." };
        await noah.Refused(422, "/overtime", Ask(Today.AddDays(-1)));
        await noah.Refused(422, "/overtime", Ask(day, 13));
        await noah.Do("/overtime", Ask(day));
        await noah.Refused(409, "/overtime", Ask(day));
        var id = Id((await noah.Get("/week")).GetProperty("overtime")[0]);
        object Yes(decimal hours, string to = "19:30:00") => new { approve = true, reason = "Needed.", hours, from = "17:00:00", to };
        await noah.Refused(404, $"/overtime/{id}/decide", Yes(2));
        await (await app.As("sarah.king")).Refused(404, $"/overtime/{id}/decide", Yes(2));
        var ruby = await app.As("ruby.evans");
        await ruby.Refused(422, $"/overtime/{id}/decide", Yes(3));
        await ruby.Refused(422, $"/overtime/{id}/decide", Yes(2, "18:00:00"));
        await ruby.Refused(422, $"/overtime/{id}/decide", new { approve = true, reason = "Needed." });
        await ruby.Do($"/overtime/{id}/decide", Yes(1.5m));
        await ruby.Refused(409, $"/overtime/{id}/decide", new { approve = false, reason = "x" });
        await noah.Refused(409, $"/overtime/{id}/withdraw", Ok);

        // Time that has already passed today cannot be approved in advance.
        await noah.Do("/overtime", Ask(Today));
        var late = Id((await noah.Get("/week")).GetProperty("overtime").EnumerateArray().First(o => o.GetProperty("date").GetString() == Today.ToString("yyyy-MM-dd")));
        await ruby.Refused(409, $"/overtime/{late}/decide", new { approve = true, reason = "Needed.", hours = 0.25m, from = "00:00:00", to = "23:59:00" });
        await noah.Do($"/overtime/{late}/withdraw", Ok);

        // Ten hours on a normal day nobody approved: kept, and shown as extra.
        var worked = Today.AddDays(-1);
        while (!CostRules.IsWorkday(worked)) worked = worked.AddDays(-1);
        await noah.Do("/hours", new { requestId = Guid.NewGuid(), date = worked, start = "08:00:00", finish = "18:30:00", breakMinutes = 30, note = "Month end." });
        var extra = (await noah.Get("/week")).GetProperty("extra")[0];
        Assert.Equal((2m, 0m), (extra.GetProperty("hours").GetDecimal(), extra.GetProperty("approved").GetDecimal()));
        Assert.Contains((await ruby.Get("/team")).GetProperty("extra").EnumerateArray(), x => x.GetProperty("employee").GetString() == "Noah Bennett");
    }

    [Fact]
    public async Task Reports_follow_the_same_access_as_the_work()
    {
        async Task<List<string>> Titles(string who) => (await (await app.As(who)).Get("/reports")).GetProperty("parts").EnumerateArray().Select(p => p.GetProperty("title").GetString()!).ToList();
        Assert.Equal(["Claims", "People in Claims"], await Titles("grace.wilson"));
        Assert.Equal(["Claims", "People in Claims", "Money"], await Titles("helen.moore"));
        Assert.Equal(["People in Finance", "Money"], await Titles("ruby.evans"));
        Assert.Equal(["Quotes and policies", "People in Underwriting"], await Titles("kate.morgan"));
        Assert.Equal(["Quotes and policies", "Claims", "People, all departments", "Money"], await Titles("david.clark"));
        foreach (var who in new[] { "mia.carter", "liam.walker", "noah.bennett", "priya.shah", "alex.young" }) Assert.Equal(403, await (await app.As(who)).GetStatus("/reports"));
        Assert.Equal(422, await (await app.As("grace.wilson")).GetStatus($"/reports?from={Today:yyyy-MM-dd}&to={Today.AddDays(-1):yyyy-MM-dd}"));
    }

    [Fact]
    public async Task Report_figures_count_what_they_say()
    {
        var grace = await app.As("grace.wilson");
        async Task<int> New() => int.Parse((await grace.Get($"/reports?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}")).GetProperty("parts")[0].GetProperty("figures").EnumerateArray().First(f => f.GetProperty("name").GetString() == "New claims").GetProperty("value").GetString()!);
        var before = await New();
        var c = await Case.Register(app);
        Assert.Equal(before + 1, await New());
        // The same claim registered yesterday belongs to the period before.
        await app.Data(async db => await db.Claims.Where(x => x.Id == c.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, DateTimeOffset.UtcNow.AddDays(-1))));
        Assert.Equal(before, await New());
    }

    [Fact]
    public async Task The_records_behind_a_figure_match_it_and_follow_the_same_access()
    {
        await Case.Register(app);
        var period = $"from={Today.AddDays(-29):yyyy-MM-dd}&to={Today:yyyy-MM-dd}";
        foreach (var who in new[] { "david.clark", "grace.wilson", "ruby.evans", "kate.morgan" })
        {
            var person = await app.As(who);
            foreach (var f in (await person.Get("/reports?" + period)).GetProperty("parts").EnumerateArray().SelectMany(p => p.GetProperty("figures").EnumerateArray()))
            {
                if (f.GetProperty("detail").GetString() is not { } what) continue;
                var rows = (await person.Get($"/reports/detail?what={what}&{period}")).GetProperty("rows").GetArrayLength();
                // Counts must match. Money and shares are a sum or a part of the records listed.
                if (int.TryParse(f.GetProperty("value").GetString(), out var shown)) Assert.Equal((who, what, shown), (who, what, rows));
            }
        }
        Assert.Equal(403, await (await app.As("grace.wilson")).GetStatus($"/reports/detail?what=payments&{period}"));
        Assert.Equal(403, await (await app.As("ruby.evans")).GetStatus($"/reports/detail?what=new-claims&{period}"));
        Assert.Equal(403, await (await app.As("liam.walker")).GetStatus($"/reports/detail?what=tasks&{period}"));
        Assert.Equal(403, await (await app.As("liam.walker")).GetStatus($"/reports/detail.csv?what=tasks&{period}"));
        Assert.Equal(403, await (await app.As("liam.walker")).GetStatus("/reports/charts"));
        Assert.Equal(404, await (await app.As("grace.wilson")).GetStatus($"/reports/detail?what=secrets&{period}"));
        Assert.Equal(422, await (await app.As("grace.wilson")).GetStatus("/reports/detail?what=new-claims&from=2020-01-01&to=2026-01-01"));
    }

    [Fact]
    public async Task Home_shows_each_job_only_its_own_figures()
    {
        async Task<List<string>> Charts(string who) => (await (await app.As(who)).Get("/home")).GetProperty("charts").EnumerateArray().Select(c => c.GetProperty("title").GetString()!).ToList();
        Assert.Equal(["My open claims by stage"], await Charts("liam.walker"));
        Assert.Equal(["Settlements paid"], await Charts("noah.bennett"));
        Assert.Contains("Premium earned and settlements paid", await Charts("david.clark"));
        Assert.Empty(await Charts("alex.young"));
        Assert.Empty((await (await app.As("alex.young")).Get("/home")).GetProperty("figures").EnumerateArray());
    }

    [Fact]
    public async Task A_home_figure_and_the_list_it_opens_have_the_same_number()
    {
        await Case.Register(app);
        var opened = 0;
        foreach (var who in new[] { "mia.carter", "liam.walker", "grace.wilson", "helen.moore", "priya.shah", "david.clark" })
        {
            var person = await app.As(who);
            foreach (var f in (await person.Get("/home")).GetProperty("figures").EnumerateArray())
            {
                if (f.GetProperty("link").GetString() is not { } link) continue;
                Assert.Equal(f.GetProperty("value").GetString(), $"{(await person.Get(link)).GetProperty("total").GetInt32()}");
                opened++;
            }
        }
        Assert.True(opened >= 9);
        Assert.Equal(404, await (await app.As("grace.wilson")).GetStatus("/claims?show=anything"));
        Assert.Equal(403, await (await app.As("alex.young")).GetStatus("/renewals"));
    }

    [Fact]
    public void An_exported_cell_never_runs_as_a_formula()
    {
        var text = System.Text.Encoding.UTF8.GetString(Insights.Csv(new("T", ["A", "B"], [new(null, ["=1+1", "-12.50"]), new(null, ["say \"hi\"", "@x"])], false)));
        Assert.Contains("\"'=1+1\",\"-12.50\"", text);
        Assert.Contains("\"say \"\"hi\"\"\",\"'@x\"", text);
    }
}
