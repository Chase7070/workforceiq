using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WorkforceIQ.Api;

namespace WorkforceIQ.Tests;

/// <summary>The real application on the real workforceiq_test database, rebuilt from empty for each run.</summary>
public class App : WebApplicationFactory<Program>, IAsyncLifetime
{
    const string Connection = "Host=127.0.0.1;Database=workforceiq_test";
    public const string Password = "test-only-password";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Core", Connection);
        builder.UseSetting("Demo:Password", Password);
        builder.UseSetting("Demo:History", "false");
        builder.UseSetting("Assistant:Url", "http://127.0.0.1:18765/");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
    }

    public async Task InitializeAsync()
    {
        await using var db = new Db(new DbContextOptionsBuilder<Db>().UseNpgsql(Connection).Options);
        await db.Database.ExecuteSqlRawAsync("drop schema public cascade; create schema public;");
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    readonly Dictionary<string, Person> people = [];

    /// <summary>For example As("liam.walker"). Signs in once and keeps the session.</summary>
    public async Task<Person> As(string name)
    {
        if (people.TryGetValue(name, out var known)) return known;
        return people[name] = await SignIn(name);
    }

    /// <summary>Call after a test ends someone's sessions.</summary>
    public void Forget(string name) => people.Remove(name);

    public async Task<Person> SignIn(string name)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-WorkforceIQ", "1");
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = name + "@workforceiq.example", password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return new Person(client, name);
    }

    /// <summary>"Liam Walker" is liam.walker.</summary>
    public string Named(JsonElement name) => name.GetString()!.ToLowerInvariant().Replace(' ', '.');

    public async Task Data(Func<Db, Task> work)
    {
        using var scope = Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<Db>());
    }
}

[CollectionDefinition("app")]
public class AppCollection : ICollectionFixture<App>;

public class Person(HttpClient client, string name)
{
    public string Name => name;
    public HttpClient Client => client;

    public async Task<JsonElement> Get(string path)
    {
        var r = await client.GetAsync("/api/v1" + path);
        Assert.True(r.IsSuccessStatusCode, $"{name} GET {path}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async Task<int> GetStatus(string path) => (int)(await client.GetAsync("/api/v1" + path)).StatusCode;

    public async Task<JsonElement?> Do(string path, object? body = null)
    {
        var r = await client.PostAsJsonAsync("/api/v1" + path, body ?? new { });
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{name} POST {path}: {(int)r.StatusCode} {text}");
        return text == "" ? null : JsonDocument.Parse(text).RootElement;
    }

    /// <summary>The action must be refused with this code. Returns the message shown to the person.</summary>
    public async Task<string> Refused(int status, string path, object? body = null)
    {
        var r = await client.PostAsJsonAsync("/api/v1" + path, body ?? new { });
        var text = await r.Content.ReadAsStringAsync();
        Assert.True((int)r.StatusCode == status, $"{name} POST {path}: expected {status}, got {(int)r.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("error").GetString()!;
    }
}
