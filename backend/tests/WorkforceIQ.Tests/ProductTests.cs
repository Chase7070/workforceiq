using System.Text.Json;
using WorkforceIQ.Api;

namespace WorkforceIQ.Tests;

[Collection("app")]
public class ProductTests(App app)
{
    static readonly DateOnly Today = new Desk(null!, TimeProvider.System, new()).Today;

    static Dictionary<string, object?> Car(int customer, string plate, string model = "Toyota Corolla") => new()
    {
        ["requestId"] = Guid.NewGuid(), ["kind"] = "New", ["product"] = "Car", ["customerId"] = customer, ["yearBuilt"] = 2018, ["insuredItem"] = model, ["registration"] = plate, ["youngestDriver"] = 40,
        ["declaredClaims"] = 0, ["sumInsured"] = 20_000m, ["excess"] = 500m, ["startsOn"] = Today,
    };

    async Task<int> Customer() => (await (await app.As("mia.carter")).Do("/customers", new { name = "Test Driver", email = $"{Guid.NewGuid():N}@customer.example", phone = "Not a real number", identityChecked = true, requestId = Guid.NewGuid() }))!.Value.GetProperty("id").GetInt32();
    static string Plate() => Guid.NewGuid().ToString("N")[..6];
    async Task<JsonElement> Quote(Dictionary<string, object?> body)
    {
        var mia = await app.As("mia.carter");
        return await mia.Get($"/quotes/{(await mia.Do("/quotes", body))!.Value.GetProperty("id").GetInt32()}");
    }
    async Task<int> Issue(JsonElement quote)
    {
        var mia = await app.As("mia.carter");
        await mia.Do($"/quotes/{quote.GetProperty("id").GetInt32()}/accept", new { identityChecked = true, note = "Agreed by phone." });
        return (await mia.Get($"/quotes/{quote.GetProperty("id").GetInt32()}")).GetProperty("policy").GetProperty("id").GetInt32();
    }

    [Fact]
    public async Task A_car_has_its_own_price_limits_and_reasons_to_ask_an_underwriter()
    {
        var customer = await Customer();
        var q = await Quote(Car(customer, Plate()));
        Assert.Equal(("Ready", 810m), (q.GetProperty("status").GetString(), q.GetProperty("premium").GetDecimal()));

        var young = Car(customer, Plate());
        (young["youngestDriver"], young["modified"]) = (19, true);
        q = await Quote(young);
        Assert.Equal("Referred", q.GetProperty("status").GetString());
        Assert.Equal(["The youngest driver is under 21.", "The car was modified."], q.GetProperty("referralReasons").EnumerateArray().Select(r => r.GetString()!));

        var mia = await app.As("mia.carter");
        foreach (var (key, value) in new (string, object?)[] { ("sumInsured", 500_000m), ("registration", "TOOLONG1"), ("registration", null), ("youngestDriver", null), ("youngestDriver", 12), ("yearBuilt", 1900) })
        {
            var bad = Car(customer, Plate());
            bad[key] = value;
            await mia.Refused(422, "/quotes", bad);
        }
    }

    [Fact]
    public async Task The_same_plate_is_never_insured_twice_but_a_house_and_its_contents_can_be()
    {
        var (customer, plate, mia) = (await Customer(), Plate(), await app.As("mia.carter"));
        await Issue(await Quote(Car(customer, plate)));
        Assert.Contains("This car is already insured", await mia.Refused(409, "/quotes", Car(customer, plate.ToUpperInvariant(), "Toyota Corolla GX")));

        var address = $"{Guid.NewGuid():N} Test Street, Mount Eden";
        Dictionary<string, object?> Home(string product, decimal sum) => new()
        {
            ["requestId"] = Guid.NewGuid(), ["kind"] = "New", ["product"] = product, ["customerId"] = customer, ["yearBuilt"] = 1990, ["insuredItem"] = address, ["construction"] = "Timber", ["floodRisk"] = "None", ["occupancy"] = "Owner",
            ["declaredClaims"] = 0, ["sumInsured"] = sum, ["excess"] = 500m, ["startsOn"] = Today,
        };
        await Issue(await Quote(Home("House", 600_000m)));
        var contents = await Quote(Home("Contents", 60_000m));
        Assert.Equal(420m, contents.GetProperty("premium").GetDecimal());
        var id = await Issue(contents);
        Assert.StartsWith("CON-", (await mia.Get($"/policies/{id}")).GetProperty("number").GetString());
        await mia.Refused(409, "/quotes", Home("Contents", 50_000m));
    }

    [Fact]
    public async Task A_car_can_be_changed_and_claimed_for()
    {
        var (customer, mia) = (await Customer(), await app.As("mia.carter"));
        var policy = await Issue(await Quote(Car(customer, Plate())));
        var change = Car(customer, "");
        (change["kind"], change["policyId"], change["sumInsured"], change["product"]) = ("Change", policy, 22_000m, "House");
        Assert.Equal(("Car", "Ready"), (await Quote(change)) is var q ? (q.GetProperty("product").GetString(), q.GetProperty("status").GetString()) : default);

        var claim = (await mia.Do("/claims", new { requestId = Guid.NewGuid(), policyId = policy, lossDate = Today, whatHappened = "The car was stolen and found damaged.", affectedAreas = "Ignition", contactChannel = "Email", policeReport = true }))!.Value.GetProperty("id").GetInt32();
        var seen = await (await app.As("david.clark")).Get($"/claims/{claim}");
        Assert.Equal(["Photographs of the damage", "Itemised repair estimate", "Police report number"], seen.GetProperty("evidence").EnumerateArray().Select(e => e.GetProperty("name").GetString()!));
    }
}
