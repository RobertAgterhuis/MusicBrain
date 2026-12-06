using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sonstellation.Application.Evals;
using Sonstellation.Application.Ports;
using Sonstellation.Application.Query;
using Sonstellation.Domain.Admin;
using Sonstellation.Infrastructure.Admin;
using Sonstellation.Infrastructure.Narration;

namespace Sonstellation.Evals;

/// <summary>
/// AI-06 evals of NL questions (FR-080): <c>query-check</c> grades every recording offline (CI); <c>query-record</c> asks the model live
/// with the key from the admin screen (costs money). Only the default query model gates.
/// </summary>
internal static class QueryEvalCommands
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    // Files stay readable in review: non-ASCII written as is. Only for files on disk, never for HTML.
    private static readonly JsonSerializerOptions Readable = new(Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string ScenarioDir(EvalFiles files) => Path.Combine(files.Root, "query", "scenarios");

    private static string RecordingDir(EvalFiles files, string model) => Path.Combine(files.Root, "query", "recordings", QueryPrompt.Version, model);

    private static List<QueryScenario> Scenarios(EvalFiles files) =>
        [.. Directory.GetFiles(ScenarioDir(files), "*.json").Order(StringComparer.Ordinal).Select(Read<QueryScenario>)];

    public static int Check(EvalFiles files, string? reportFile, string gateModel)
    {
        var scenarios = Scenarios(files).ToDictionary(s => s.Id, StringComparer.Ordinal);
        var dir = Path.Combine(files.Root, "query", "recordings", QueryPrompt.Version);
        var recordings = Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(Read<QueryRecording>).ToList()
            : [];
        var rows = new List<(QueryRecording Rec, QueryEvalResult? Result, string? Problem)>();
        foreach (var rec in recordings)
        {
            if (!scenarios.TryGetValue(rec.ScenarioId, out var scenario)) rows.Add((rec, null, $"no scenario '{rec.ScenarioId}'"));
            else if (rec.ScenarioVersion != scenario.Version || rec.Question != scenario.Question) rows.Add((rec, null, "stale: record it again"));
            else rows.Add((rec, QueryGrader.Grade(scenario, rec.Output), null));
        }

        var missing = scenarios.Keys.Where(id => !rows.Any(r => r.Rec.ScenarioId == id && r.Rec.Model == gateModel && r.Problem is null))
            .Order(StringComparer.Ordinal).ToList();
        var ci = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(ci, $"# Query evals — {QueryPrompt.Version}").AppendLine();
        sb.AppendLine(ci, $"{scenarios.Count} scenarios, {rows.Count} recordings. Gated model: {gateModel} (the default query model); others for comparison.")
            .AppendLine();
        sb.AppendLine("| Scenario | Model | Result | Outcome | Total ms | Tokens in/out |").AppendLine("|---|---|---|---|---|---|");
        foreach (var (rec, result, problem) in rows.OrderBy(r => r.Rec.ScenarioId, StringComparer.Ordinal).ThenBy(r => r.Rec.Model, StringComparer.Ordinal))
        {
            var fail = rec.Model == gateModel ? "FAIL" : "fail (not gated)";
            var verdict = problem is not null ? $"{fail}: {problem}" : result!.Passed ? "pass" : $"{fail}: " + string.Join("; ", result.Failures).Replace("|", "\\|", StringComparison.Ordinal);
            sb.AppendLine(ci, $"| {rec.ScenarioId} | {rec.Model} | {verdict} | {result?.Outcome} | {rec.TotalMs} | {rec.InputTokens}/{rec.OutputTokens} |");
        }

        foreach (var id in missing) sb.AppendLine(ci, $"| {id} | {gateModel} | FAIL: no current passing recording for {QueryPrompt.Version} | | | |");
        sb.AppendLine().AppendLine("| Model | Recordings | Passed | Median total ms | Output tokens |").AppendLine("|---|---|---|---|---|");
        foreach (var group in rows.Where(r => r.Problem is null).GroupBy(r => r.Rec.Model).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var total = group.Select(r => r.Rec.TotalMs).Order().ToList();
            sb.AppendLine(ci, $"| {group.Key} | {group.Count()} | {group.Count(r => r.Result!.Passed)} | {total[(total.Count - 1) / 2]} | {group.Sum(r => r.Rec.OutputTokens)} |");
        }

        var report = sb.ToString();
        Console.WriteLine(report);
        if (reportFile is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportFile))!);
            File.WriteAllText(reportFile, report);
        }

        var failed = rows.Count(r => r.Rec.Model == gateModel && (r.Problem is not null || r.Result is { Passed: false })) + missing.Count;
        return failed == 0 ? 0 : 1;
    }

    public static async Task<int> Record(EvalFiles files, IHost host, string providerName, string model, string? only)
    {
        ArgumentNullException.ThrowIfNull(host);
        var provider = providerName switch
        {
            "anthropic" => AiProvider.Anthropic,
            "openai-compatible" => AiProvider.OpenAiCompatible,
            _ => throw new ArgumentException("provider must be anthropic or openai-compatible"),
        };
        await using var scope = host.Services.CreateAsyncScope();
        var languageModel = scope.ServiceProvider.GetRequiredService<ILanguageModel>();
        var baseUrl = provider == AiProvider.OpenAiCompatible
            ? (await scope.ServiceProvider.GetRequiredService<IAdminStore>().GetSettingsAsync(CancellationToken.None))?.Settings.OpenAiCompatibleBaseUrl
            : null;
        var failures = 0;
        foreach (var scenario in Scenarios(files).Where(s => only is null || s.Id == only))
        {
            var request = new LanguageModelRequest(provider, model, baseUrl, QueryPrompt.SystemPrompt, QueryPrompt.UserPrompt(scenario.Question),
                QueryPrompt.OutputSchema, QueryPrompt.MaxOutputTokens);
            var output = new StringBuilder();
            ModelUsage? usage = null;
            var clock = Stopwatch.StartNew();
            try
            {
                await foreach (var chunk in languageModel.StreamAsync(request, CancellationToken.None))
                {
                    if (chunk is ModelUsage u) usage = u;
                    else if (chunk is ModelText text) output.Append(text.Text);
                }
            }
            catch (LanguageModelException ex)
            {
                Console.Error.WriteLine($"{scenario.Id}: {ex.Failure} — {ex.Message} {ex.InnerException?.GetType().Name}: {ex.InnerException?.Message}");
                failures++;
                continue;
            }

            var recording = new QueryRecording(scenario.Id, scenario.Version, scenario.Question, QueryPrompt.Version, provider.WireName(), model,
                DateTimeOffset.UtcNow, output.ToString(), usage?.InputTokens ?? 0, usage?.OutputTokens ?? 0, clock.ElapsedMilliseconds);
            var file = Path.Combine(RecordingDir(files, model), scenario.Id + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(recording, Readable).ReplaceLineEndings("\n") + "\n");
            var result = QueryGrader.Grade(scenario, recording.Output);
            Console.WriteLine($"{scenario.Id}: {(result.Passed ? "pass" : "FAIL " + string.Join("; ", result.Failures))} · {clock.ElapsedMilliseconds} ms · " +
                $"{recording.InputTokens}/{recording.OutputTokens} tokens");
        }

        return failures == 0 ? 0 : 1;
    }

    private static T Read<T>(string file) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(file), Options) ?? throw new InvalidDataException($"{file} is empty.");
}
