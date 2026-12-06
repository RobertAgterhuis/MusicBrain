using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sonstellation.Integration.Tests;

/// <summary>FR-090 / ADR 0004 §5: the personal endpoints need a signed-in user; the first call creates the account (issuer + subject only).</summary>
public sealed class PersonalApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData("GET", "/api/v1/me")]
    [InlineData("GET", "/api/v1/me/maps")]
    [InlineData("POST", "/api/v1/me/export")]
    [InlineData("DELETE", "/api/v1/me")]
    public async Task Personal_endpoints_refuse_an_anonymous_caller(string method, string path)
    {
        using var response = await Send(null, method, path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_invalid_token_is_refused() =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Send(TestTokens.Create("s", null, [], otherKey: true), "GET", "/api/v1/me")).StatusCode);

    [Fact]
    public async Task The_first_call_creates_the_account_and_the_next_finds_it()
    {
        var subject = "person-" + Guid.NewGuid();
        var first = await MeAsync(TestTokens.User(subject));
        var again = await MeAsync(TestTokens.User(subject));
        var other = await MeAsync(TestTokens.User("other-" + Guid.NewGuid()));

        Assert.Equal(first.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid());
        Assert.NotEqual(first.GetProperty("id").GetGuid(), other.GetProperty("id").GetGuid());
        Assert.False(first.GetProperty("isAdministrator").GetBoolean());
        // NFR-06: nothing about the person beyond the account id and its creation time.
        Assert.Equal(["createdAt", "id", "isAdministrator"], first.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_administrator_is_told_so()
    {
        var me = await MeAsync(TestTokens.Admin("admin-" + Guid.NewGuid()));
        Assert.True(me.GetProperty("isAdministrator").GetBoolean());
    }

    [Fact]
    public async Task The_account_answer_is_never_cached()
    {
        using var response = await Send(TestTokens.User("cache-" + Guid.NewGuid()), "GET", "/api/v1/me");
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    private async Task<JsonElement> MeAsync(string token)
    {
        using var response = await Send(token, "GET", "/api/v1/me");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<HttpResponseMessage> Send(string? token, string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await factory.CreateClient().SendAsync(request);
    }
}
