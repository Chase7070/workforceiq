using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using WorkforceIQ.Api;

// Dates and amounts in messages read the same on every computer, whatever its language.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;

services.AddDbContext<Db>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Core") ?? throw new InvalidOperationException("Set ConnectionStrings:Core.")));
services.AddIdentityCore<Account>(o =>
{
    o.User.RequireUniqueEmail = true;
    o.Password.RequiredLength = 12;
    o.Password.RequireNonAlphanumeric = o.Password.RequireUppercase = o.Password.RequireDigit = false;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
}).AddEntityFrameworkStores<Db>().AddSignInManager();
services.AddAuthentication(IdentityConstants.ApplicationScheme).AddCookie(IdentityConstants.ApplicationScheme, o =>
{
    o.Cookie.Name = "workforceiq";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
});
services.AddAuthorization();
services.AddSingleton(TimeProvider.System);
services.AddScoped<CurrentUser>().AddScoped<Desk>().AddScoped<ClaimActions>().AddScoped<PaymentActions>().AddScoped<Cover>().AddScoped<Costs>().AddScoped<Work>().AddScoped<Staffing>().AddScoped<Reports>().AddScoped<Insights>().AddScoped<Ledger>().AddScoped<Views>().AddScoped<People>();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<PolicyHelp>(c => { c.BaseAddress = new(builder.Configuration["Assistant:Url"] ?? "http://127.0.0.1:8765/"); c.Timeout = TimeSpan.FromMinutes(3); });
services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    // A missing amount or outcome is refused. It must never quietly become zero or the first choice.
    o.SerializerOptions.RespectRequiredConstructorParameters = true;
    o.SerializerOptions.RespectNullableAnnotations = true;
});
services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
services.AddOpenApi();

var app = builder.Build();

app.Use(async (http, next) =>
{
    http.Response.Headers.CacheControl = "no-store";
    http.Response.Headers.XContentTypeOptions = "nosniff";
    try { await next(); }
    catch (RuleException e) when (!http.Response.HasStarted) { await Fail(http, e.Status, e.Message); }
    catch (BadHttpRequestException e) when (!http.Response.HasStarted) { await Fail(http, e.StatusCode, "Some of the information is missing or in the wrong format."); }
    catch (Exception e) when (!http.Response.HasStarted && !http.RequestAborted.IsCancellationRequested)
    {
        app.Logger.LogError(e, "Request failed: {Method} {Path}", http.Request.Method, http.Request.Path);
        await Fail(http, 500, "Something went wrong and nothing was saved. Try again.");
    }
});

// A page on another site cannot set this header, so it cannot make changes with someone's cookie.
app.Use(async (http, next) =>
{
    if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method) && http.Request.Headers["X-WorkforceIQ"] != "1")
        throw Refuse.Forbidden("This request did not come from the WorkforceIQ page.");
    await next();
});

app.UseAuthentication();
app.UseAuthorization();

// The cookie only says who signed in. Whether they may still work here is checked on every request.
app.Use(async (http, next) =>
{
    if (http.User.Identity?.IsAuthenticated == true)
    {
        var users = http.RequestServices.GetRequiredService<UserManager<Account>>();
        var db = http.RequestServices.GetRequiredService<Db>();
        var id = int.TryParse(users.GetUserId(http.User), out var n) ? n : 0;
        var account = await db.Users.Include(a => a.Employee).ThenInclude(e => e.Department).Include(a => a.Employee).ThenInclude(e => e.Delegations).FirstOrDefaultAsync(a => a.Id == id);
        if (account is { Enabled: true, Employee.Employed: true } && http.User.FindFirst("AspNet.Identity.SecurityStamp")?.Value == account.SecurityStamp)
            http.RequestServices.GetRequiredService<CurrentUser>().Employee = account.Employee;
    }
    await next();
});

var api = app.MapGroup("/api/v1");
api.MapGet("/health", async (Db db) => await db.Database.CanConnectAsync() ? Results.Ok(new { Status = "ok" }) : Results.StatusCode(503));

api.MapPost("/auth/login", async (Login r, UserManager<Account> users, SignInManager<Account> signIn, Db db, TimeProvider clock) =>
{
    const string wrong = "The email or password is wrong, or the account cannot be used.";
    var account = await users.FindByEmailAsync(r.Email ?? "");
    if (account == null) throw new RuleException(401, wrong);
    var check = await signIn.CheckPasswordSignInAsync(account, r.Password ?? "", lockoutOnFailure: true);
    var employee = await db.Employees.Include(e => e.Department).FirstAsync(e => e.Id == account.EmployeeId);
    var ok = check.Succeeded && account.Enabled && employee.Employed;
    db.Audit.Add(new AuditEvent { At = clock.GetUtcNow(), ActorId = employee.Id, Action = ok ? "Signed in" : "Sign-in refused", Scope = AuditScope.System });
    await db.SaveChangesAsync();
    if (!ok) throw new RuleException(401, wrong);
    await signIn.SignInAsync(account, isPersistent: false);
    return Views.Me(employee);
});

if (builder.Configuration.GetValue<bool>("Demo:ListAccounts"))
    api.MapGet("/auth/demo-accounts", async (Db db) => await db.Users.Where(a => a.Enabled).OrderBy(a => a.EmployeeId)
        .Select(a => new { a.Email, a.Employee.Name, a.Employee.Position }).ToListAsync());

var signedIn = api.MapGroup("").AddEndpointFilter(async (context, next) =>
    context.HttpContext.RequestServices.GetRequiredService<CurrentUser>().Known ? await next(context) : throw new RuleException(401, "Sign in first."));

signedIn.MapPost("/auth/logout", async (HttpContext http, UserManager<Account> users, SignInManager<Account> signIn) =>
{
    // A new stamp ends every copy of this session, not just the cookie in this browser.
    await users.UpdateSecurityStampAsync((await users.GetUserAsync(http.User))!);
    await signIn.SignOutAsync();
    return Results.NoContent();
});
signedIn.MapGet("/me", (CurrentUser me) => Views.Me(me.Employee));
signedIn.MapGet("/tasks", (Views v) => v.Tasks());
signedIn.MapPost("/tasks/{id:int}/reassign", async (int id, ReassignTask r, ClaimActions a) => { await a.Reassign(id, r.EmployeeId, r.Reason, r.ForIndependence); return Results.NoContent(); });
signedIn.MapGet("/policies", (Views v) => v.Policies());
signedIn.MapGet("/claims", (Views v, string? search, ClaimStatus? status, string? show, int? page) => v.Claims(search, status, show, page ?? 1));
signedIn.MapPost("/claims", async (RegisterClaim r, ClaimActions a) => new { Id = await a.Register(r) });
signedIn.MapGet("/claims/{id:int}/help", (int id, PolicyHelp h) => h.Facts(id));
signedIn.MapPost("/claims/{id:int}/help", (int id, HelpQuestion r, PolicyHelp h) => h.Ask(id, r));
signedIn.MapPost("/claims/{id:int}/help/section", (int id, HelpSection r, PolicyHelp h) => h.Section(id, r));
signedIn.MapPost("/claims/{id:int}/help/new", async (int id, PolicyHelp h) => { await h.Forget(id); return Results.NoContent(); });
signedIn.MapGet("/claims/{id:int}", (int id, Views v) => v.Claim(id));

// Changes answer with nothing. The page then loads the claim again, as this person is now allowed to see it.
void Change<T>(string path, Func<ClaimActions, int, T, Task> act) where T : class =>
    signedIn.MapPost("/claims/{id:int}/" + path, async (int id, T body, ClaimActions a) => { await act(a, id, body); return Results.NoContent(); });
void ChangePart<T>(string path, Func<ClaimActions, int, int, T, Task> act) where T : class =>
    signedIn.MapPost("/claims/{id:int}/" + path, async (int id, int part, T body, ClaimActions a) => { await act(a, id, part, body); return Results.NoContent(); });
void Pay<T>(string path, Func<PaymentActions, int, int, T, Task> act) where T : class =>
    signedIn.MapPost("/claims/{id:int}/payments/{part:int}/" + path, async (int id, int part, T body, PaymentActions a) => { await act(a, id, part, body); return Results.NoContent(); });

Change<EvidenceRequest>("evidence-request", (a, id, r) => a.RequestEvidence(id, r));
ChangePart<EvidenceUpdate>("evidence/{part:int}", (a, id, part, r) => a.UpdateEvidence(id, part, r));
Change<RaiseHold>("holds", (a, id, r) => a.Raise(id, r));
ChangePart<ClearHold>("holds/{part:int}/clear", (a, id, part, r) => a.Clear(id, part, r));
Change<NewProposal>("proposals", (a, id, r) => a.Propose(id, r));
ChangePart<Assessment>("proposals/{part:int}/assess", (a, id, part, r) => a.Assess(id, part, r));
ChangePart<Reason>("proposals/{part:int}/decide", (a, id, part, r) => a.Decide(id, part, r));
ChangePart<Reason>("proposals/{part:int}/return", (a, id, part, r) => a.Return(id, part, r));
Change<NewProposal>("revise", (a, id, r) => a.Revise(id, r));
Change<Reason>("reviews", (a, id, r) => a.RequestReview(id, r));
ChangePart<ReviewResult>("reviews/{part:int}/complete", (a, id, part, r) => a.CompleteReview(id, part, r));
Change<Reason>("close", (a, id, r) => a.Close(id, r));

signedIn.MapPost("/claims/{id:int}/payments", async (int id, NewPayment r, PaymentActions a) => { await a.Prepare(id, r); return Results.NoContent(); });
Pay<Reason>("resolve", (a, id, part, r) => a.Resolve(id, part, r));
Pay<Reason>("cancel", (a, id, part, r) => a.Cancel(id, part, r));
Pay<Reason>("release", (a, id, part, r) => a.Release(id, part, r));
Pay<Reason>("escalate", (a, id, part, r) => a.Escalate(id, part, r));
Pay<PaymentResult>("result", (a, id, part, r) => a.Result(id, part, r));
signedIn.MapPost("/claims/{id:int}/reconcile", async (int id, Reason r, PaymentActions a) => { await a.Reconcile(id, r); return Results.NoContent(); });
signedIn.MapPost("/claims/{id:int}/declare-interest", async (int id, PaymentActions a) => { await a.DeclareInterest(id); return Results.NoContent(); });

signedIn.MapGet("/hours", (Costs c) => c.Hours());
signedIn.MapPost("/hours", async (NewTime r, Costs c) => { await c.RecordTime(r); return Results.NoContent(); });
signedIn.MapPost("/claims/{id:int}/fees", async (int id, NewFee r, Costs c) => { await c.AddFee(id, r); return Results.NoContent(); });
signedIn.MapPost("/claims/{id:int}/fees/{part:int}/decide", async (int id, int part, FeeDecision r, Costs c) => { await c.DecideFee(id, part, r); return Results.NoContent(); });
signedIn.MapPost("/claims/{id:int}/fees/{part:int}/withdraw", async (int id, int part, Reason r, Costs c) => { await c.WithdrawFee(id, part, r); return Results.NoContent(); });
signedIn.MapPost("/claims/{id:int}/fees/{part:int}/reverse", async (int id, int part, Reason r, Costs c) => { await c.ReverseFee(id, part, r); return Results.NoContent(); });
signedIn.MapGet("/costs", (Costs c, DateOnly? month) => c.Month(month));
signedIn.MapPost("/budgets", async (NewBudget r, Costs c) => { await c.SetBudget(r); return Results.NoContent(); });

signedIn.MapGet("/customers", (Cover c, string? search, int? page) => c.Customers(search, page ?? 1));
signedIn.MapPost("/customers", async (CustomerDetails r, Cover c) => new { Id = await c.AddCustomer(r) });
signedIn.MapGet("/customers/{id:int}", (int id, Cover c) => c.Customer(id));
signedIn.MapPost("/customers/{id:int}", async (int id, CustomerDetails r, Cover c) => { await c.EditCustomer(id, r); return Results.NoContent(); });
signedIn.MapGet("/quotes", (Cover c, QuoteStatus? status, string? show, int? page) => c.Quotes(status, show, page ?? 1));
signedIn.MapGet("/renewals", (Cover c, int? page) => c.RenewalList(page ?? 1));
signedIn.MapPost("/quotes", async (NewQuote r, Cover c) => new { Id = await c.AddQuote(r) });
signedIn.MapGet("/quotes/{id:int}", (int id, Cover c) => c.Quote(id));
signedIn.MapPost("/quotes/{id:int}/decide", async (int id, QuoteDecision r, Cover c) => { await c.Decide(id, r); return Results.NoContent(); });
signedIn.MapPost("/quotes/{id:int}/accept", async (int id, CustomerAgreement r, Cover c) => { await c.Accept(id, r); return Results.NoContent(); });
signedIn.MapPost("/quotes/{id:int}/withdraw", async (int id, Reason r, Cover c) => { await c.Withdraw(id, r); return Results.NoContent(); });
signedIn.MapGet("/policies/{id:int}", (int id, Cover c) => c.Policy(id));
signedIn.MapPost("/policies/{id:int}/cancel", async (int id, CancelPolicy r, Cover c) => { await c.Cancel(id, r); return Results.NoContent(); });

signedIn.MapGet("/week", (Work w) => w.Mine());
signedIn.MapGet("/team", (Work w) => w.Team());
signedIn.MapGet("/ledger", (Ledger l) => l.Overview());
signedIn.MapGet("/ledger/{id:int}", (int id, Ledger l) => l.See(id));
signedIn.MapPost("/ledger", async (PrepareBatch r, Ledger l) => new { Id = await l.Prepare(r) });
signedIn.MapPost("/ledger/{id:int}/send", async (int id, Ledger l) => { await l.Send(id); return Results.NoContent(); });
signedIn.MapPost("/ledger/{id:int}/move", async (int id, Ledger l) => { await l.MoveDates(id); return Results.NoContent(); });
signedIn.MapPost("/ledger/{id:int}/cancel", async (int id, Reason r, Ledger l) => { await l.Cancel(id, r); return Results.NoContent(); });
signedIn.MapPost("/ledger/close", async (CloseMonth r, Ledger l) => { await l.Close(r); return Results.NoContent(); });
signedIn.MapGet("/home", (Insights i) => i.Home());
signedIn.MapGet("/reports/charts", (Insights i) => i.Charts());
signedIn.MapGet("/reports/detail", (Insights i, string what, DateOnly from, DateOnly to) => i.Detail(what, from, to));
signedIn.MapGet("/reports/detail.csv", async (Insights i, string what, DateOnly from, DateOnly to) => Results.File(Insights.Csv(await i.Detail(what, from, to)), "text/csv", $"{what}-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}.csv"));
signedIn.MapGet("/reports", (Reports r, DateOnly? from, DateOnly? to) => r.For(from, to));
void Plan<T>(string path, Func<Work, int, T, Task> act) where T : class =>
    signedIn.MapPost(path, async (int id, T body, Work w) => { await act(w, id, body); return Results.NoContent(); });
void Add<T>(string path, Func<Work, T, Task> act) where T : class =>
    signedIn.MapPost(path, async (T body, Work w) => { await act(w, body); return Results.NoContent(); });
signedIn.MapPost("/away", async (NewAbsence r, Staffing s) => { await s.SetAway(r); return Results.NoContent(); });
signedIn.MapPost("/away/{id:int}/cancel", async (int id, Staffing s) => { await s.CancelAway(id); return Results.NoContent(); });
signedIn.MapPost("/away/{id:int}/move", async (int id, Staffing s) => { await s.MoveLeft(id); return Results.NoContent(); });
signedIn.MapPost("/team/{id:int}/skills", async (int id, NewSkills r, Staffing s) => { await s.SetSkills(id, r); return Results.NoContent(); });
Add<NewCommitment>("/commitments", (w, r) => w.AddCommitment(r));
Plan<Nothing>("/commitments/{id:int}/cancel", (w, id, _) => w.CancelCommitment(id));
Plan<Remaining>("/tasks/{id:int}/remaining", (w, id, r) => w.SetRemaining(id, r));
Add<NewOvertime>("/overtime", (w, r) => w.RequestOvertime(r));
Plan<Nothing>("/overtime/{id:int}/withdraw", (w, id, _) => w.WithdrawOvertime(id));
Plan<OvertimeDecision>("/overtime/{id:int}/decide", (w, id, r) => w.DecideOvertime(id, r));
Add<NewConcern>("/concerns", (w, r) => w.RaiseConcern(r));
Plan<Nothing>("/concerns/{id:int}/withdraw", (w, id, _) => w.WithdrawConcern(id));
Plan<ConcernAppeal>("/concerns/{id:int}/appeal", (w, id, r) => w.Appeal(id, r));
Plan<ConcernAnswer>("/concerns/{id:int}/answer", (w, id, r) => w.AnswerConcern(id, r));

signedIn.MapGet("/people", (People p) => p.List());
signedIn.MapPost("/people/{id:int}/access", async (int id, SetAccess r, People p) => { await p.SetAccess(id, r.Enabled); return Results.NoContent(); });

if (app.Environment.IsDevelopment()) app.MapOpenApi();

// Creates or updates the tables, then adds the demo data to an empty database.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Db>();
    await db.Database.MigrateAsync();
    if (builder.Configuration["Demo:Password"] is { Length: > 0 } password)
    {
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Account>>();
        await Seed.Run(db, users, password);
        if (builder.Configuration.GetValue<bool>("Demo:History")) await DemoHistory.Run(builder.Configuration.GetConnectionString("Core")!, users, password, app.Logger);
    }
}

app.Run();

static Task Fail(HttpContext http, int status, string message)
{
    http.Response.StatusCode = status;
    return http.Response.WriteAsJsonAsync(new { error = message });
}

record Login(string? Email = null, string? Password = null);
record ReassignTask(int EmployeeId, string? Reason = null, bool ForIndependence = false);
record SetAccess(bool Enabled);
record Nothing;

public partial class Program;
