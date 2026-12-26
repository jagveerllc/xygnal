using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Xygnal.Tests;

/// <summary>The API as it runs, on a test's own database, with <see cref="TestAccounts"/> in place of Accounts.</summary>
internal sealed class TestApp(PostgresFixture database, Dictionary<string, string?>? settings = null) : WebApplicationFactory<Program>
{
    /// <summary>The address of the workspace that <see cref="TestAccounts"/> gives.</summary>
    public const string Studio = "/api/workspaces/studio";

    public TestAccounts Accounts { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        var own = new Dictionary<string, string?>
        {
            ["App:Role"] = "api", ["Database:Migrate"] = "skip", ["ConnectionStrings:Database"] = database.ConnectionString
        };
        foreach (var (key, value) in TestAccounts.Settings.Concat(own).Concat(settings ?? [])) builder.UseSetting(key, value);
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureTestServices(services =>
        {
            // Its timer would keep each stopped app in memory for two minutes.
            services.ConfigureHttpClientDefaults(http => http.SetHandlerLifetime(Timeout.InfiniteTimeSpan));
            services.AddHttpClient("accounts").ConfigurePrimaryHttpMessageHandler(() => Accounts);
        });
    }

    /// <summary>The person, with a token that has what <see cref="Accounts"/> says now.</summary>
    public HttpClient SignIn() => With(Accounts.Token());

    public HttpClient With(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Makes an API key as the person, and returns a client that uses it.</summary>
    public async Task<(HttpClient Client, string Token, string Id)> CreateKeyAsync(params string[] scopes)
    {
        using var ada = SignIn();
        var created = await ReadAsync(await ada.PostAsJsonAsync(Studio + "/api-keys", new { name = "Workstation", scopes = new[] { "read" }.Concat(scopes) }));
        var token = created.GetProperty("secret").GetString()!;
        return (With(token), token, created.GetProperty("key").GetProperty("id").GetString()!);
    }

    /// <summary>As if ten minutes had passed: the next use of a key asks Accounts again.</summary>
    public void ForgetAnswers() => ((MemoryCache)Services.GetRequiredService<IMemoryCache>()).Clear();

    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>The problem a refusal answers with, after checking its shape.</summary>
    public static async Task<JsonElement> RefusedAsync(HttpResponseMessage response, int status, string code)
    {
        Assert.Equal((status, "application/problem+json"), ((int)response.StatusCode, response.Content.Headers.ContentType?.MediaType));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((code, code), (body.GetProperty("type").GetString(), body.GetProperty("code").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("detail").GetString()));
        return body;
    }

    /// <summary>A connected assistant's first message.</summary>
    public static Task<HttpResponseMessage> InitializeAsync(HttpClient client) => McpAsync(client, "initialize", new
    {
        protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "tester", version = "1" }
    });

    public static async Task<HttpResponseMessage> McpAsync(HttpClient client, string method, object parameters)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method, @params = parameters })
        };
        message.Headers.Accept.ParseAdd("application/json, text/event-stream");
        return await client.SendAsync(message);
    }
}
