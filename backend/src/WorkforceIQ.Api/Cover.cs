using System.Net.Mail;
using Microsoft.EntityFrameworkCore;

namespace WorkforceIQ.Api;

public record CustomerDetails(string Name, string Email, string Phone, bool IdentityChecked, Guid? RequestId = null, int? Version = null);
public record NewQuote(Guid RequestId, QuoteKind Kind, int CustomerId, int YearBuilt, int DeclaredClaims, decimal SumInsured, decimal Excess, DateOnly? StartsOn = null, string? InsuredItem = null, int? PolicyId = null,
    Construction? Construction = null, FloodRisk? FloodRisk = null, Occupancy? Occupancy = null,
    Product Product = Product.House, string? Registration = null, int? YoungestDriver = null, bool BusinessUse = false, bool ParkedOnStreet = false, bool Modified = false, bool Alarm = false);
public record QuoteDecision(bool Accept, string Reason, decimal Loading = 0, decimal? Excess = null, string? Conditions = null);
public record CustomerAgreement(bool IdentityChecked, string Note);
public record CancelPolicy(DateOnly From, string Reason, bool IdentityChecked);

/// <summary>Customers, quotes, underwriting and policies. Every change locks the customer it is about.</summary>
public class Cover(Desk desk)
{
    Db Db => desk.Db;
    Employee Me => desk.Me;
    static object Can(RuleException? no) => new { Allowed = no == null, Why = no?.Message };
    static void Check(RuleException? no) { if (no != null) throw no; }
    static string Text(string? value, string what, int max = 500) => ClaimActions.Text(value, what, max);

    void Log(int customerId, string action, string detail) =>
        Db.Audit.Add(new AuditEvent { At = desk.Now, ActorId = Me.Id, CustomerId = customerId, Action = action, Detail = detail, Scope = AuditScope.Insurance });

    RuleException? ServiceBlock() => Me.Position == Position.CustomerServiceOfficer ? null : Refuse.Forbidden("Only Customer Service can do this.");

    static void Identity(bool confirmed)
    {
        if (!confirmed) throw Refuse.Invalid("Check who you are speaking to first, and tick the box to record it.");
    }

    async Task Change(int customerId, Func<Task> action)
    {
        await using var tx = await Db.Database.BeginTransactionAsync();
        await Db.Database.ExecuteSqlAsync($"select 1 from \"Customers\" where \"Id\" = {customerId} for no key update");
        await desk.LoadStaff();
        await action();
        await Db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>The same form sent twice waits here, then finds what the first one made.</summary>
    Task Once(Guid requestId) => requestId == Guid.Empty ? throw Refuse.Invalid("The request has no identifier. Reload the page and try again.")
        : Db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({requestId.ToString()}, 0))");

    // ---------- customers ----------

    void Fill(Customer c, CustomerDetails r)
    {
        c.Name = Text(r.Name, "the name", 120);
        c.Email = Text(r.Email, "the email", 200);
        c.Phone = Text(r.Phone, "the phone number", 40);
        if (!MailAddress.TryCreate(c.Email, out var mail) || mail.Address != c.Email) throw Refuse.Invalid("Enter a complete email address.");
    }

    public async Task<int> AddCustomer(CustomerDetails r)
    {
        Check(ServiceBlock());
        Identity(r.IdentityChecked);
        var c = new Customer { RequestId = r.RequestId ?? throw Refuse.Invalid("The request has no identifier. Reload the page and try again.") };
        Fill(c, r);
        await using var tx = await Db.Database.BeginTransactionAsync();
        await Once(c.RequestId.Value);
        if (await Db.Customers.Where(x => x.RequestId == c.RequestId).Select(x => (int?)x.Id).FirstOrDefaultAsync() is { } existing) return existing;
        await Db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({"customer:" + c.Email.ToLowerInvariant()}, 0))");
        await EmailIsFree(c);
        Db.Customers.Add(c);
        await Db.SaveChangesAsync();
        Log(c.Id, "Customer added", "Identity was checked.");
        await Db.SaveChangesAsync();
        await tx.CommitAsync();
        return c.Id;
    }

    async Task EmailIsFree(Customer c)
    {
        var email = c.Email.ToLowerInvariant();
        if (await Db.Customers.AnyAsync(x => x.Id != c.Id && x.Email.ToLower() == email)) throw Refuse.Conflict("Another customer already uses this email. Search for them first.");
    }

    public Task EditCustomer(int id, CustomerDetails r) => Change(id, async () =>
    {
        Check(ServiceBlock());
        var c = await Db.Customers.FirstOrDefaultAsync(c => c.Id == id) ?? throw Refuse.Missing();
        if (c.Version != r.Version) throw Refuse.Conflict("Someone else changed these details. Reload to see them before you save yours.");
        Identity(r.IdentityChecked);
        var before = (c.Name, c.Email, c.Phone);
        Fill(c, r);
        await EmailIsFree(c);
        var changed = new[] { (before.Name != c.Name, "name"), (before.Email != c.Email, "email"), (before.Phone != c.Phone, "phone") }.Where(x => x.Item1).Select(x => x.Item2).ToList();
        if (changed.Count == 0) throw Refuse.Invalid("Nothing has changed.");
        c.Version++;
        // The old and new values stay out of the history, which more people can read.
        Log(id, "Contact details changed", $"Changed: {string.Join(", ", changed)}. Identity was checked.");
    });

    public async Task<object> Customers(string? search, int page)
    {
        if (!CoverRules.SeesCustomers(Me.Position)) throw Refuse.Forbidden("Your job does not include customer records.");
        const int size = 20;
        var found = Db.Customers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = Views.Like(search);
            found = found.Where(c => EF.Functions.ILike(c.Name, like) || EF.Functions.ILike(c.Email, like) || Db.Policies.Any(p => p.CustomerId == c.Id && (EF.Functions.ILike(p.Number, like) || EF.Functions.ILike(p.InsuredItem, like))));
        }
        var total = await found.CountAsync();
        var pages = Math.Max(1, (total + size - 1) / size);
        page = Math.Clamp(page, 1, pages);
        var today = desk.Today;
        var rows = await found.OrderBy(c => c.Name).ThenBy(c => c.Id).Skip((page - 1) * size).Take(size)
            .Select(c => new { c.Id, c.Name, c.Email, Addresses = Db.Policies.Where(p => p.CustomerId == c.Id && p.EndsOn > today).OrderBy(p => p.Id).Select(p => p.InsuredItem).ToList() }).ToListAsync();
        return new { Total = total, Page = page, Pages = pages, Rows = rows, CanAdd = ServiceBlock() == null };
    }

    public async Task<object> Customer(int id)
    {
        if (!CoverRules.SeesCustomers(Me.Position)) throw Refuse.Missing();
        var c = await Db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id) ?? throw Refuse.Missing();
        var policies = await Db.Policies.AsNoTracking().Include(p => p.Versions).Where(p => p.CustomerId == id).OrderByDescending(p => p.EndsOn).ThenByDescending(p => p.Id).AsSplitQuery().ToListAsync();
        var claims = CoverRules.IsUnderwriting(Me.Position) ? null : await Db.Claims.AsNoTracking().Where(x => x.Policy.CustomerId == id).OrderByDescending(x => x.Id).Select(x => new { x.Id, x.Reference, x.Status, x.LossDate, Address = x.Policy.InsuredItem }).ToListAsync();
        return new
        {
            c.Id, c.Name, c.Email, c.Phone, c.Version, CanEdit = ServiceBlock() == null, Claims = claims,
            Policies = policies.Select(p => new { p.Id, p.Number, p.Product, p.InsuredItem, p.StartsOn, p.EndsOn, State = p.State(desk.Today), p.TermsOn(desk.Today).SumInsured }),
            Quotes = CoverRules.SeesQuotes(Me.Position) ? await Rows(QuoteRows(Db.Quotes.Where(q => q.CustomerId == id))) : null,
            History = await Db.Audit.AsNoTracking().Where(a => a.CustomerId == id).OrderByDescending(a => a.Id).Take(100).Select(a => new { a.Id, a.At, Who = a.Actor!.Name, a.Action, a.Detail }).ToListAsync(),
        };
    }

    // ---------- quotes ----------

    public async Task<int> AddQuote(NewQuote r)
    {
        Check(ServiceBlock());
        var made = 0;
        await Change(r.CustomerId, async () =>
        {
            await Once(r.RequestId);
            if (await Db.Quotes.Where(q => q.RequestId == r.RequestId).Select(q => (int?)q.Id).FirstOrDefaultAsync() is { } existing) { made = existing; return; }
            if (!await Db.Customers.AnyAsync(c => c.Id == r.CustomerId)) throw Refuse.Invalid("Choose a customer.");
            var q = new Quote
            {
                RequestId = r.RequestId, Kind = r.Kind, CustomerId = r.CustomerId, YearBuilt = r.YearBuilt,
                DeclaredClaims = r.DeclaredClaims, SumInsured = AuthorityRules.CheckAmount(r.SumInsured), Excess = CheckExcess(r.Excess), PreparedById = Me.Id, PreparedAt = desk.Now,
            };
            if (r.DeclaredClaims is < 0 or > 50) throw Refuse.Invalid("Enter how many claims the customer made in the last five years.");

            decimal? currentSum = null;
            decimal oldPremium = 0;
            if (r.Kind == QuoteKind.New)
            {
                q.Product = Enum.IsDefined(r.Product) ? r.Product : throw Refuse.Invalid("Choose what to insure.");
                q.InsuredItem = Text(r.InsuredItem, q.Product == Product.Car ? "the make and model" : "the address of the house", 180);
                if (q.Product == Product.Car)
                {
                    var plate = (r.Registration ?? "").Trim().ToUpperInvariant();
                    if (plate.Length is < 1 or > 6 || !plate.All(char.IsAsciiLetterOrDigit)) throw Refuse.Invalid("Enter the number plate, up to six letters and numbers.");
                    q.InsuredItem = $"{r.YearBuilt} {q.InsuredItem}, {plate}";
                }
                q.StartsOn = r.StartsOn ?? throw Refuse.Invalid("Enter the first day of cover.");
                q.EndsOn = q.StartsOn.AddYears(1);
                await NotInsuredTwice(q);
            }
            else
            {
                var p = await Db.Policies.Include(p => p.Versions).FirstOrDefaultAsync(p => p.Id == r.PolicyId && p.CustomerId == r.CustomerId) ?? throw Refuse.Invalid("Choose one of this customer's policies.");
                Check(r.Kind == QuoteKind.Change ? ChangeBlock(p) : await RenewBlock(p));
                (q.PolicyId, q.Product, q.InsuredItem, q.BasedOnVersion) = (p.Id, p.Product, p.InsuredItem, p.Latest.Number);
                (currentSum, oldPremium) = (p.Latest.SumInsured, p.Latest.Premium);
                (q.StartsOn, q.EndsOn) = r.Kind == QuoteKind.Renewal ? (p.EndsOn, p.EndsOn.AddYears(1)) : (r.StartsOn ?? throw Refuse.Invalid("Enter the day the change starts."), p.EndsOn);
                if (r.Kind == QuoteKind.Change && (q.StartsOn < p.Latest.From || q.StartsOn >= p.EndsOn)) throw Refuse.Invalid("The change must start during the policy, and not before an earlier change.");
            }
            CheckRisk(q, r);
            if (q.StartsOn < desk.Today || r.Kind == QuoteKind.New && q.StartsOn > desk.Today.AddDays(90)) throw Refuse.Invalid("Cover can start from today up to 90 days ahead. It never starts in the past.");

            var since = desk.Today.AddYears(-5);
            var same = CoverRules.Same(q.Product, q.InsuredItem);
            var earlier = await Db.Claims.Where(c => c.LossDate >= since && c.Policy.Product == q.Product).Select(c => new { c.Policy.CustomerId, c.Policy.InsuredItem }).ToListAsync();
            q.KnownClaims = earlier.Count(c => c.CustomerId == q.CustomerId || CoverRules.Same(q.Product, c.InsuredItem) == same);

            Reprice(q, oldPremium);
            q.ReferralReasons = CoverRules.ReferralReasons(q, currentSum);
            q.Status = q.ReferralReasons.Count == 0 ? QuoteStatus.Ready : QuoteStatus.Referred;
            if (q.Status == QuoteStatus.Ready) q.ValidUntil = OpenUntil(q);
            q.Reference = await Db.NextReference("QTE", "quote_number", desk.Today.Year);
            Db.Quotes.Add(q);
            await Db.SaveChangesAsync();
            Log(q.CustomerId, "Quote prepared", q.Status == QuoteStatus.Ready ? $"{q.Reference} for {q.InsuredItem}. Standard terms can be offered." : $"{q.Reference} for {q.InsuredItem} needs an underwriter.");
            made = q.Id;
        });
        return made;
    }

    /// <summary>Cover never starts in the past, so an offer cannot stay open longer than its first day.</summary>
    DateOnly OpenUntil(Quote q) => desk.Today.AddDays(CoverRules.ValidDays) is var last && last < q.StartsOn ? last : q.StartsOn;

    /// <summary>Why an open quote can no longer be used, although nobody closed it. Null when it is still good.</summary>
    async Task<string?> Outdated(Quote q)
    {
        if (q.Status is not (QuoteStatus.Ready or QuoteStatus.Referred)) return null;
        if (q.StartsOn < desk.Today) return "The first day of cover has passed, and cover never starts in the past.";
        if (q.ValidUntil < desk.Today) return "The offer has expired.";
        if (q.Policy is { } p && (p.CancelledAt != null || p.Latest.Number != q.BasedOnVersion)) return "The policy changed after this quote was prepared.";
        return q.Kind != QuoteKind.Change && await InsuredUnder(q) is { } number ? $"This {CoverRules.Word(q.Product)} is already insured under {number} during that time." : null;
    }

    void CheckRisk(Quote q, NewQuote r)
    {
        var range = CoverRules.Ranges[q.Product];
        if (q.SumInsured < range.Lowest || q.SumInsured > range.Highest) throw Refuse.Invalid($"The sum insured must be between {Words.Money(range.Lowest)} and {Words.Money(range.Highest)}.");
        if (q.Product == Product.Car)
        {
            if (r.YearBuilt < 1950 || r.YearBuilt > desk.Today.Year + 1) throw Refuse.Invalid("Enter the year the car was made.");
            if (r.YoungestDriver is not (>= 16 and <= 110)) throw Refuse.Invalid("Enter the age of the youngest driver, 16 or older.");
            (q.YoungestDriver, q.BusinessUse, q.ParkedOnStreet, q.Modified) = (r.YoungestDriver, r.BusinessUse, r.ParkedOnStreet, r.Modified);
            return;
        }
        if (q.Product == Product.House && (r.YearBuilt < 1840 || r.YearBuilt > desk.Today.Year)) throw Refuse.Invalid("Enter the year the house was built.");
        if (q.Product == Product.House) q.Construction = r.Construction ?? throw Refuse.Invalid("Choose what the house is built from.");
        q.FloodRisk = r.FloodRisk ?? throw Refuse.Invalid("Choose the flood risk.");
        q.Occupancy = r.Occupancy ?? throw Refuse.Invalid("Choose how the house is used.");
        if (q.Product == Product.Contents) (q.YearBuilt, q.Alarm) = (0, r.Alarm);
    }

    static decimal CheckExcess(decimal excess) => CoverRules.Excesses.Contains(excess) ? excess : throw Refuse.Invalid("Choose one of the listed excess amounts.");

    void Reprice(Quote q, decimal oldPremium)
    {
        (q.Premium, q.Lines) = CoverRules.Price(q, q.StartsOn.Year);
        q.Adjustment = null;
        if (q.Kind != QuoteKind.Change) return;
        var starts = Db.Policies.Local.First(p => p.Id == q.PolicyId).StartsOn;
        q.Adjustment = CoverRules.Share(q.Premium - oldPremium, q.StartsOn, starts, q.EndsOn);
    }

    async Task NotInsuredTwice(Quote q)
    {
        // Two people quoting the same thing at the same moment wait for each other here.
        await Db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({"cover:" + CoverRules.Same(q.Product, q.InsuredItem)}, 0))");
        if (await InsuredUnder(q) is { } number) throw Refuse.Conflict($"This {CoverRules.Word(q.Product)} is already insured under {number} during that time.");
    }

    /// <summary>A policy cancelled from its first day never covered anything, so it does not count.</summary>
    async Task<string?> InsuredUnder(Quote q)
    {
        var same = CoverRules.Same(q.Product, q.InsuredItem);
        var overlapping = await Db.Policies.Where(p => p.Product == q.Product && p.StartsOn < q.EndsOn && p.EndsOn > q.StartsOn && p.EndsOn > p.StartsOn).Select(p => new { p.Number, p.InsuredItem }).ToListAsync();
        return overlapping.FirstOrDefault(p => CoverRules.Same(q.Product, p.InsuredItem) == same)?.Number;
    }

    RuleException? ChangeBlock(InsurancePolicy p) => ServiceBlock() ?? (p.CancelledAt != null ? Refuse.Conflict("This policy was cancelled.") : p.EndsOn <= desk.Today ? Refuse.Conflict("This policy has ended.") : null);

    /// <summary>Open until the first day of the new year of cover, because that still leaves no gap.</summary>
    async Task<RuleException?> RenewBlock(InsurancePolicy p) => (p.CancelledAt == null && p.EndsOn == desk.Today ? ServiceBlock() : ChangeBlock(p))
        ?? (p.EndsOn > desk.Today.AddDays(CoverRules.RenewalWindowDays) ? Refuse.Conflict($"This policy can be renewed in the last {CoverRules.RenewalWindowDays} days, from {p.EndsOn.AddDays(-CoverRules.RenewalWindowDays):d MMM yyyy}.")
        : await Db.Policies.AnyAsync(x => x.RenewsId == p.Id && x.CancelledAt == null) ? Refuse.Conflict("This policy was already renewed.") : null);

    async Task ChangeQuote(int id, Func<Quote, Task> action)
    {
        if (!CoverRules.SeesQuotes(Me.Position)) throw Refuse.Missing();
        var customerId = await Db.Quotes.Where(q => q.Id == id).Select(q => (int?)q.CustomerId).FirstOrDefaultAsync() ?? throw Refuse.Missing();
        await Change(customerId, async () => await action(await Db.Quotes.Include(q => q.Policy).ThenInclude(p => p!.Versions).FirstAsync(q => q.Id == id)));
    }

    /// <summary>Like claims: the job, the personal written limit and independence are checked separately.</summary>
    RuleException? DecideBlock(Quote q, Employee e)
    {
        if (!CoverRules.IsUnderwriting(e.Position)) return Refuse.Forbidden("Only an underwriter can decide this.");
        if (q.Status != QuoteStatus.Referred) return Refuse.Conflict("This quote is not waiting for an underwriter.");
        if (q.PreparedById == e.Id) return Refuse.Forbidden("Someone else must decide a quote you prepared.");
        return AuthorityRules.Current(e.Delegations, DelegationKind.Underwriting, q.SumInsured, desk.Today) == null ? Refuse.Forbidden($"Your written limit does not cover {Words.Money(q.SumInsured)}.") : null;
    }

    public Task Decide(int id, QuoteDecision r) => ChangeQuote(id, async q =>
    {
        Check(DecideBlock(q, desk.Staff.FirstOrDefault(e => e.Id == Me.Id) ?? throw Refuse.Missing()));
        if (await Outdated(q) is { } old) throw Refuse.Conflict(old + " Customer Service must prepare a new quote.");
        q.DecisionReason = Text(r.Reason, "the reasons for your decision", 2000);
        if (r.Accept)
        {
            if (r.Loading is < 0 or > 200 || decimal.Round(r.Loading, 2) != r.Loading) throw Refuse.Invalid("The extra percentage must be between 0 and 200.");
            var excess = CheckExcess(r.Excess ?? q.Excess);
            if (excess < q.Excess) throw Refuse.Invalid("You can raise the excess the customer chose, not lower it.");
            q.Loading = r.Loading;
            q.Excess = excess;
            q.Conditions = string.IsNullOrWhiteSpace(r.Conditions) ? "" : Text(r.Conditions, "the conditions", 1000);
            Reprice(q, q.Policy?.Latest.Premium ?? 0);
            q.ValidUntil = OpenUntil(q);
        }
        q.Status = r.Accept ? QuoteStatus.Ready : QuoteStatus.Declined;
        q.DecidedById = Me.Id;
        q.DecidedAt = desk.Now;
        q.DelegationReference = AuthorityRules.Current(Me.Delegations, DelegationKind.Underwriting, q.SumInsured, desk.Today)!.Reference;
        Log(q.CustomerId, r.Accept ? "Underwriter offers cover" : "Underwriter declines cover", q.Reference);
    });

    async Task<RuleException?> AcceptBlock(Quote q)
    {
        if (ServiceBlock() is { } no) return no;
        if (q.Status != QuoteStatus.Ready) return Refuse.Conflict("There is no open offer to accept.");
        return await Outdated(q) is { } old ? Refuse.Conflict(old + " Prepare a new quote.") : null;
    }

    /// <summary>The customer says yes. Only now does cover exist or change. No money is collected.</summary>
    public Task Accept(int id, CustomerAgreement r) => ChangeQuote(id, async q =>
    {
        Check(await AcceptBlock(q));
        Identity(r.IdentityChecked);
        q.ClosingNote = Text(r.Note, "how the customer agreed");
        var version = new PolicyVersion { Number = 1, From = q.StartsOn, SumInsured = q.SumInsured, Excess = q.Excess, Premium = q.Premium, Conditions = q.Conditions, QuoteId = q.Id };
        if (q.Kind == QuoteKind.Change)
        {
            version.Number = q.Policy!.Latest.Number + 1;
            q.Policy.Versions.Add(version);
        }
        else
        {
            if (q.Policy != null) Check(await RenewBlock(q.Policy));
            await NotInsuredTwice(q);
            var renews = q.Policy;
            q.Policy = new() { Number = await Db.NextPolicyNumber(CoverRules.Ranges[q.Product].Prefix), CustomerId = q.CustomerId, Product = q.Product, InsuredItem = q.InsuredItem, StartsOn = q.StartsOn, EndsOn = q.EndsOn, RenewsId = renews?.Id, Versions = [version] };
        }
        q.Status = QuoteStatus.Accepted;
        q.AcceptedAt = desk.Now;
        Log(q.CustomerId, q.Kind switch { QuoteKind.New => "Policy issued", QuoteKind.Renewal => "Policy renewed", _ => "Policy changed" }, $"{q.Policy.Number} from {q.StartsOn:d MMM yyyy}, under {q.Reference}. Identity was checked.");
    });

    RuleException? WithdrawBlock(Quote q) => ServiceBlock() ?? (q.Status is QuoteStatus.Ready or QuoteStatus.Referred ? null : Refuse.Conflict("This quote is already finished."));

    public Task Withdraw(int id, Reason r) => ChangeQuote(id, q =>
    {
        Check(WithdrawBlock(q));
        q.ClosingNote = Text(r.Text, "the reason");
        q.Status = QuoteStatus.Withdrawn;
        Log(q.CustomerId, "Quote withdrawn", q.Reference);
        return Task.CompletedTask;
    });

    record QuoteRow(int Id, string Reference, QuoteKind Kind, Product Product, string Customer, string Address, decimal SumInsured, decimal Premium, QuoteStatus Status, bool Expired, DateTimeOffset PreparedAt, DateOnly StartsOn, DateOnly EndsOn);

    IQueryable<QuoteRow> QuoteRows(IQueryable<Quote> quotes)
    {
        var today = desk.Today;
        return quotes.AsNoTracking().OrderByDescending(q => q.Id).Select(q => new QuoteRow(q.Id, q.Reference, q.Kind, q.Product, q.Customer.Name, q.InsuredItem, q.SumInsured, q.Premium, q.Status,
            (q.Status == QuoteStatus.Ready || q.Status == QuoteStatus.Referred) && (q.StartsOn < today || q.ValidUntil != null && q.ValidUntil < today || q.Policy != null && (q.Policy.CancelledAt != null || q.Policy.Versions.Max(v => v.Number) != q.BasedOnVersion)), q.PreparedAt, q.StartsOn, q.EndsOn));
    }

    /// <summary>The rows, with quotes for something that was insured in the meantime marked as out of date.</summary>
    async Task<List<QuoteRow>> Rows(IQueryable<QuoteRow> query)
    {
        var rows = await query.ToListAsync();
        bool Open(QuoteRow r) => r is { Expired: false, Status: QuoteStatus.Ready or QuoteStatus.Referred, Kind: not QuoteKind.Change };
        if (!rows.Any(Open)) return rows;
        var insured = (await Db.Policies.Where(p => p.EndsOn > desk.Today && p.EndsOn > p.StartsOn).Select(p => new { p.Product, p.InsuredItem, p.StartsOn, p.EndsOn }).ToListAsync()).ToLookup(p => CoverRules.Same(p.Product, p.InsuredItem));
        return rows.Select(r => Open(r) && insured[CoverRules.Same(r.Product, r.Address)].Any(p => p.StartsOn < r.EndsOn && p.EndsOn > r.StartsOn) ? r with { Expired = true } : r).ToList();
    }

    public async Task<object> Quotes(QuoteStatus? status, string? show, int page)
    {
        if (!CoverRules.SeesQuotes(Me.Position)) throw Refuse.Forbidden("Your job does not include quotes.");
        const int size = 20;
        var found = status == null ? Db.Quotes : Db.Quotes.Where(q => q.Status == status);
        if (!string.IsNullOrEmpty(show)) found = Insights.Pick(found, show, desk);
        var total = await found.CountAsync();
        var pages = Math.Max(1, (total + size - 1) / size);
        page = Math.Clamp(page, 1, pages);
        return new { Total = total, Page = page, Pages = pages, Rows = await Rows(QuoteRows(found).Skip((page - 1) * size).Take(size)) };
    }

    /// <summary>Referred quotes this person may decide. Underwriters share one queue, and the lowest suitable level sees it first.</summary>
    public async Task<List<object>> ToDecide()
    {
        if (!CoverRules.IsUnderwriting(Me.Position)) return [];
        if (desk.Staff.Count == 0) await desk.LoadStaff();
        var today = desk.Today;
        var open = await Db.Quotes.AsNoTracking().Include(q => q.Customer).Include(q => q.Policy).ThenInclude(p => p!.Versions).Where(q => q.Status == QuoteStatus.Referred && q.StartsOn >= today).OrderBy(q => q.StartsOn).ThenBy(q => q.Id).ToListAsync();
        var mine = new List<object>();
        foreach (var q in open.Where(q => desk.Staff.Where(e => DecideBlock(q, e) == null) is var able && able.Any(e => e.Id == Me.Id) && able.Min(e => e.Position) == Me.Position))
            if (await Outdated(q) == null) mine.Add(new { q.Id, q.Reference, Customer = q.Customer.Name, Address = q.InsuredItem, q.StartsOn, Reasons = q.ReferralReasons });
        return mine;
    }

    public async Task<object> Quote(int id)
    {
        if (!CoverRules.SeesQuotes(Me.Position)) throw Refuse.Missing();
        await desk.LoadStaff();
        var q = await Db.Quotes.AsNoTracking().Include(q => q.Customer).Include(q => q.PreparedBy).Include(q => q.DecidedBy).Include(q => q.Policy).ThenInclude(p => p!.Versions).FirstOrDefaultAsync(q => q.Id == id) ?? throw Refuse.Missing();
        var outdated = await Outdated(q);
        return new
        {
            q.Id, q.Reference, q.Kind, q.Status, Outdated = outdated, Customer = new { q.Customer.Id, q.Customer.Name }, Policy = q.Policy == null ? null : new { q.Policy.Id, q.Policy.Number },
            q.Product, q.InsuredItem, q.YoungestDriver, q.BusinessUse, q.ParkedOnStreet, q.Modified, q.Alarm, q.YearBuilt, q.Construction, q.FloodRisk, q.Occupancy, q.DeclaredClaims, q.KnownClaims, q.SumInsured, q.Excess, q.StartsOn, q.EndsOn, q.Premium, q.Lines, q.Adjustment, q.Conditions, q.ReferralReasons,
            PreparedBy = q.PreparedBy.Name, q.PreparedAt, DecidedBy = q.DecidedBy?.Name, q.DecidedAt, q.DecisionReason, DelegationReference = CoverRules.IsUnderwriting(Me.Position) ? q.DelegationReference : "", q.ValidUntil, q.ClosingNote,
            WaitingFor = desk.Staff.Where(e => outdated == null && DecideBlock(q, e) == null).OrderBy(e => e.Position).Select(e => e.Name), Excesses = CoverRules.Excesses.Where(x => x >= q.Excess),
            CanDecide = Can(outdated != null ? Refuse.Conflict(outdated) : DecideBlock(q, desk.Staff.First(e => e.Id == Me.Id))), CanAccept = Can(await AcceptBlock(q)), CanWithdraw = Can(WithdrawBlock(q)),
        };
    }

    // ---------- policies ----------

    public async Task<object> Policy(int id)
    {
        if (!CoverRules.SeesCustomers(Me.Position)) throw Refuse.Missing();
        var p = await Db.Policies.AsNoTracking().Include(p => p.Customer).Include(p => p.Versions).FirstOrDefaultAsync(p => p.Id == id) ?? throw Refuse.Missing();
        var quote = await Db.Quotes.AsNoTracking().Where(q => q.PolicyId == id && q.Status == QuoteStatus.Accepted).OrderByDescending(q => q.Id).FirstOrDefaultAsync();
        var renewed = await Db.Policies.Where(x => x.RenewsId == id && x.CancelledAt == null).Select(x => new { x.Id, x.Number }).FirstOrDefaultAsync();
        return new
        {
            p.Id, p.Number, Customer = new { p.Customer.Id, p.Customer.Name }, p.Product, p.InsuredItem, p.StartsOn, p.EndsOn, State = p.State(desk.Today), p.CancelReason, p.Refund, RenewedAs = renewed,
            Now = Terms(p.TermsOn(desk.Today)), Versions = p.Versions.OrderByDescending(v => v.Number).Select(Terms),
            // Fills in the form for the next quote.
            Risk = quote == null ? null : new { quote.YearBuilt, quote.Construction, quote.FloodRisk, quote.Occupancy, quote.YoungestDriver, quote.BusinessUse, quote.ParkedOnStreet, quote.Modified, quote.Alarm }, CoverRules.Excesses,
            CanChange = Can(ChangeBlock(p)), CanRenew = Can(await RenewBlock(p)), CanCancel = Can(ChangeBlock(p)),
        };
    }

    static object Terms(PolicyVersion v) => new { v.Number, v.From, v.SumInsured, v.Excess, v.Premium, v.Conditions, v.QuoteId };

    /// <summary>Ends cover on a day from today onwards. Losses before that day can still be claimed.</summary>
    public async Task Cancel(int id, CancelPolicy r)
    {
        if (!CoverRules.SeesCustomers(Me.Position)) throw Refuse.Missing();
        var customerId = await Db.Policies.Where(p => p.Id == id).Select(p => (int?)p.CustomerId).FirstOrDefaultAsync() ?? throw Refuse.Missing();
        await Change(customerId, async () =>
        {
            var p = await Db.Policies.Include(p => p.Versions).FirstAsync(p => p.Id == id);
            Check(ChangeBlock(p));
            Identity(r.IdentityChecked);
            if (r.From < desk.Today || r.From < p.StartsOn || r.From >= p.EndsOn) throw Refuse.Invalid("Choose a day from today, inside the policy period.");
            p.CancelReason = Text(r.Reason, "the customer's reason");
            // Each version is refunded for its own unused days.
            decimal refund = 0;
            var until = p.EndsOn;
            foreach (var v in p.Versions.OrderByDescending(v => v.Number))
            {
                var from = v.From > r.From ? v.From : r.From;
                if (from < until) refund += CoverRules.Share(v.Premium, p.EndsOn.AddDays(from.DayNumber - until.DayNumber), p.StartsOn, p.EndsOn);
                until = v.From;
                if (until <= r.From) break;
            }
            p.Refund = refund;
            p.EndsOn = r.From;
            p.CancelledAt = desk.Now;
            Log(customerId, "Policy cancelled", $"{p.Number} ends on {r.From:d MMM yyyy}. Identity was checked.");
        });
    }

    /// <summary>Policies in their last weeks with no renewal agreed. The home page counts the same ones.</summary>
    public static IQueryable<InsurancePolicy> Ending(Db db, DateOnly today) => db.Policies.Where(p => p.CancelledAt == null && p.EndsOn >= today && p.EndsOn <= today.AddDays(CoverRules.RenewalWindowDays) && !db.Policies.Any(x => x.RenewsId == p.Id && x.CancelledAt == null));

    public Task<object> RenewalList(int page) => ServiceBlock() is { } no ? throw no : RenewalsDue(page, 20);

    public async Task<object> RenewalsDue(int page, int size)
    {
        if (ServiceBlock() != null) return new { Total = 0, Page = 1, Pages = 1, Rows = Array.Empty<object>() };
        var due = Ending(Db, desk.Today);
        var total = await due.CountAsync();
        var pages = Math.Max(1, (total + size - 1) / size);
        page = Math.Clamp(page, 1, pages);
        var rows = await due.AsNoTracking().OrderBy(p => p.EndsOn).ThenBy(p => p.Id).Skip((page - 1) * size).Take(size).Select(p => new { p.Id, p.Number, Customer = p.Customer.Name, Address = p.InsuredItem, p.EndsOn }).ToListAsync();
        return new { Total = total, Page = page, Pages = pages, Rows = rows };
    }
}
