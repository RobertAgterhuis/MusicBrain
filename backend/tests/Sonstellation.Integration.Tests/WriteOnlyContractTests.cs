using System.Text.Json;

namespace Sonstellation.Integration.Tests;

/// <summary>ADR 0009 §3 follow-up: the contract itself is write-only for credentials — no schema reachable from any response has a value field.</summary>
public sealed class WriteOnlyContractTests
{
    [Fact]
    public void No_response_schema_reaches_a_credential_value()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(FixturePath.OpenApi));
        var schemas = doc.RootElement.GetProperty("components").GetProperty("schemas");
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in doc.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject())
            {
                if (!operation.Value.TryGetProperty("responses", out var responses)) continue;
                foreach (var response in responses.EnumerateObject()) Collect(response.Value, schemas, reachable);
            }
        }

        Assert.Contains("CredentialStatusDto", reachable);
        Assert.DoesNotContain("CredentialRequest", reachable);
        Assert.All(reachable, name => Assert.False(
            schemas.GetProperty(name).TryGetProperty("properties", out var properties) && properties.TryGetProperty("value", out _),
            $"Response schema {name} has a 'value' property."));
    }

    private static void Collect(JsonElement node, JsonElement schemas, HashSet<string> seen)
    {
        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in node.EnumerateObject())
                {
                    if (property.Name == "$ref" && property.Value.GetString() is { } reference && reference.StartsWith("#/components/schemas/", StringComparison.Ordinal))
                    {
                        var name = reference["#/components/schemas/".Length..];
                        if (seen.Add(name)) Collect(schemas.GetProperty(name), schemas, seen);
                    }
                    else
                    {
                        Collect(property.Value, schemas, seen);
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in node.EnumerateArray()) Collect(item, schemas, seen);
                break;
        }
    }
}
