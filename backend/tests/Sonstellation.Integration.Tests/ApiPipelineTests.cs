using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Sonstellation.Integration.Tests;

// Phase 0: the real HTTP pipeline (routing, validation, problem details, headers, health, OpenAPI) without a database.
public sealed class ApiPipelineTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string KingsX = "c3b3f3b0-1d6b-4e6c-9a0a-2b1f6d7e8a9b";
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    [InlineData("/health/startup")]
    public async Task Health_endpoints_answer_healthy(string path)
    {
        var response = await _client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/api/v1/search?q=King%27s%20X", "FR-001")]
    [InlineData("/api/v1/artists/" + KingsX, "FR-003")]
    [InlineData("/api/v1/artists/" + KingsX + "/neighborhood?types=member_of,similar_to&at=1994", "FR-002")]
    [InlineData("/api/v1/groups/" + KingsX + "/lineup", "FR-031")]
    [InlineData("/api/v1/me/maps", "FR-091")]
    public async Task Valid_requests_answer_501_with_the_requirement_and_phase(string path, string requirement)
    {
        var response = await _client.GetAsync(new Uri(path, UriKind.Relative));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith(requirement, problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/v1/search?q=", "q")]
    [InlineData("/api/v1/search?q=a&limit=21", "limit")]
    [InlineData("/api/v1/artists/" + KingsX + "/neighborhood?depth=3", "depth")]
    [InlineData("/api/v1/artists/" + KingsX + "/neighborhood?at=999", "at")]
    [InlineData("/api/v1/artists/" + KingsX + "/neighborhood?types=member_of,best_friends", "types")]
    [InlineData("/api/v1/paths?from=" + KingsX + "&to=" + KingsX, "to")]
    public async Task Invalid_input_is_rejected_at_the_boundary(string path, string field)
    {
        var response = await _client.GetAsync(new Uri(path, UriKind.Relative));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), $"Expected a validation error on '{field}'.");
    }

    [Fact]
    public async Task Responses_carry_the_baseline_security_headers()
    {
        var response = await _client.GetAsync(new Uri("/health/live", UriKind.Relative));

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenApi_document_is_served_as_version_3_1()
    {
        var doc = await _client.GetFromJsonAsync<JsonElement>(new Uri("/openapi/v1.json", UriKind.Relative));

        Assert.StartsWith("3.1", doc.GetProperty("openapi").GetString(), StringComparison.Ordinal);
        Assert.True(doc.GetProperty("paths").TryGetProperty("/api/v1/artists/{mbid}/neighborhood", out _));
    }
}
