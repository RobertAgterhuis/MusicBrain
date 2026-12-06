using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sonstellation.Application.Evals;
using Sonstellation.Application.Narration;
using Sonstellation.Application.Paths;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Catalog;
using Sonstellation.Domain.Common;
using Sonstellation.Domain.Paths;
using Sonstellation.Evals;
using Sonstellation.Infrastructure.Admin;
using Sonstellation.Infrastructure.Catalog;
using Sonstellation.Infrastructure.Narration;

// AI-06 eval runner (ADR 0007 amendment 2.4). From backend/:
//   dotnet run --project tools/Sonstellation.Evals -- check [--report <file.md>] [--gate-model <id>] offline: grade every recording (CI);
//                                                                                                  only the default narration model gates
//   dotnet run --project tools/Sonstellation.Evals -- capture <id> <from-mbid> <to-mbid> [--kind grounding|injection] [--types member_of,…]
//                                                                                                  full dump: store a route's bundle as a scenario
//   dotnet run --project tools/Sonstellation.Evals -- record --model <id> [--provider anthropic|openai-compatible] [--scenario <id>]
//                                                                                                  live, costs money: the key from the admin screen
//   dotnet run --project tools/Sonstellation.Evals -- query-check [--report <file.md>]                NL questions (FR-080), offline (CI)
//   dotnet run --project tools/Sonstellation.Evals -- query-record --model <id> [--scenario <id>]      NL questions, live, costs money
// capture and record need ConnectionStrings__Sonstellation (and the Data Protection key ring of the admin schema for record).
var command = args.FirstOrDefault() ?? "help";
var files = EvalFiles.Locate(Option(args, "--evals"));
return command switch
{
    "check" => Check(files, Option(args, "--report"), Option(args, "--gate-model") ?? AdminSettings.Defaults.NarrationModel),
    "capture" when args.Length >= 4 => await Capture(files, args[1], args[2], args[3], Option(args, "--kind") ?? "grounding", Option(args, "--description"),
        Option(args, "--types")),
    "record" when Option(args, "--model") is { } model => await Record(files, Option(args, "--provider") ?? "anthropic", model, Option(args, "--scenario")),
    "query-check" => QueryEvalCommands.Check(files, Option(args, "--report"), Option(args, "--gate-model") ?? AdminSettings.Defaults.QueryModel),
    "query-record" when Option(args, "--model") is { } model => await QueryRecord(files, Option(args, "--provider") ?? "anthropic", model, Option(args, "--scenario")),
    _ => Help(),
};

static async Task<int> QueryRecord(EvalFiles files, string provider, string model, string? only)
{
    using var host = BuildHost(admin: true);
    return await QueryEvalCommands.Record(files, host, provider, model, only);
}

static int Help()
{
    Console.WriteLine("Usage: check [--report file] | capture <id> <from> <to> [--kind k] [--types t,…] [--description d] | " +
        "record --model m [--provider p] [--scenario id] | query-check [--report file] | query-record --model m [--scenario id]");
    return 2;
}

static string? Option(string[] args, string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static IHost BuildHost(bool admin)
{
    var builder = Host.CreateApplicationBuilder();
    var connectionString = builder.Configuration.GetConnectionString("Sonstellation")
        ?? throw new InvalidOperationException("Set ConnectionStrings__Sonstellation in the environment (ADR 0009).");
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSonstellationCatalogReads(connectionString);
    builder.Services.AddSingleton<PathFinder>();
    if (admin)
    {
        builder.Services.AddSonstellationAdmin(builder.Configuration, requireProtectedKeyRing: false);
        builder.Services.AddSonstellationNarration(builder.Configuration);
    }

    return builder.Build();
}

// Offline: every recording of the current prompt version is graded against its scenario. The gated model (the default narration model) must
// have a current, passing recording for every scenario; stale or missing ones fail too (D-28: a prompt or scenario change needs a live run).
// Other models are graded and reported for comparison only. Exit code 1 when a gate fails.
static int Check(EvalFiles files, string? reportFile, string gateModel)
{
    var scenarios = files.Scenarios().ToDictionary(s => s.Id, StringComparer.Ordinal);
    var recordings = files.Recordings(NarrationPrompt.PathVersion);
    var rows = new List<(NarrationRecording Rec, NarrationEvalResult? Result, string? Problem)>();
    foreach (var (path, rec) in recordings)
    {
        if (!scenarios.TryGetValue(rec.ScenarioId, out var scenario))
        {
            rows.Add((rec, null, $"no scenario '{rec.ScenarioId}' ({path})"));
            continue;
        }

        var bundle = scenario.ToBundle();
        if (rec.ScenarioVersion != scenario.Version || rec.InputHash != bundle.InputHash)
        {
            rows.Add((rec, null, "stale: the scenario changed after this recording; record it again"));
            continue;
        }

        rows.Add((rec, NarrationGrader.Grade(scenario, bundle, rec.Output), null));
    }

    var missing = scenarios.Keys.Where(id => !rows.Any(r => r.Rec.ScenarioId == id && r.Rec.Model == gateModel && r.Problem is null))
        .Order(StringComparer.Ordinal).ToList();
    var report = Report(NarrationPrompt.PathVersion, gateModel, scenarios.Count, rows, missing);
    Console.WriteLine(report);
    if (reportFile is not null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportFile))!);
        File.WriteAllText(reportFile, report);
    }

    var failed = rows.Count(r => r.Rec.Model == gateModel && (r.Problem is not null || r.Result is { Passed: false })) + missing.Count;
    return failed == 0 ? 0 : 1;
}

static string Report(string promptVersion, string gateModel, int scenarioCount, List<(NarrationRecording Rec, NarrationEvalResult? Result, string? Problem)> rows,
    List<string> missing)
{
    var ci = CultureInfo.InvariantCulture;
    var sb = new StringBuilder();
    sb.AppendLine(ci, $"# Narration evals — {promptVersion}").AppendLine();
    sb.AppendLine(string.Create(ci, $"{scenarioCount} scenarios, {rows.Count} recordings. Gated model: {gateModel} (the default narration model); ") +
        "other models are graded for comparison only. Gates are deterministic (AI-06); timings are as recorded, not gates.").AppendLine();
    sb.AppendLine("| Scenario | Model | Result | Kept | Dropped | Coverage | Unsupported years | Intro chars | First segment ms | Total ms | Tokens in/out |");
    sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
    foreach (var (rec, result, problem) in rows.OrderBy(r => r.Rec.ScenarioId, StringComparer.Ordinal).ThenBy(r => r.Rec.Model, StringComparer.Ordinal))
    {
        var fail = rec.Model == gateModel ? "FAIL" : "fail (not gated)";
        var verdict = problem is not null ? $"{fail}: {problem}" : result!.Passed ? "pass" : $"{fail}: " + string.Join("; ", result.Failures);
        sb.AppendLine(ci, $"| {rec.ScenarioId} | {rec.Model} | {verdict} | {result?.SegmentsKept} | {result?.SegmentsDropped} | " +
            $"{result?.EvidenceCoverage:0.00} | {(result is null ? "" : string.Join(" ", result.UnsupportedYears))} | {result?.IntroChars} | " +
            $"{rec.FirstSegmentMs} | {rec.TotalMs} | {rec.InputTokens}/{rec.OutputTokens} |");
    }

    foreach (var id in missing) sb.AppendLine(ci, $"| {id} | {gateModel} | FAIL: no current passing recording for {promptVersion} | | | | | | | | |");
    sb.AppendLine().AppendLine("## Per model").AppendLine();
    sb.AppendLine("| Model | Recordings | Passed | Median first segment ms | Max first segment ms | Median total ms | Output tokens |");
    sb.AppendLine("|---|---|---|---|---|---|---|");
    foreach (var group in rows.Where(r => r.Problem is null).GroupBy(r => r.Rec.Model).OrderBy(g => g.Key, StringComparer.Ordinal))
    {
        var first = group.Select(r => r.Rec.FirstSegmentMs).OfType<long>().Order().ToList();
        var total = group.Select(r => r.Rec.TotalMs).Order().ToList();
        sb.AppendLine(ci, $"| {group.Key} | {group.Count()} | {group.Count(r => r.Result!.Passed)} | {Median(first)} | {(first.Count > 0 ? first[^1] : null)} | " +
            $"{Median(total)} | {group.Sum(r => r.Rec.OutputTokens)} |");
    }

    return sb.ToString();
}

static long? Median(List<long> sorted) => sorted.Count == 0 ? null : sorted[(sorted.Count - 1) / 2];

// Full dump: find the route like GET /paths does and store its bundle (the exact model input) as a new scenario.
static async Task<int> Capture(EvalFiles files, string id, string from, string to, string kind, string? description, string? types)
{
    var byWire = Enum.GetValues<RelationType>().ToDictionary(t => t.WireName(), StringComparer.Ordinal);
    IReadOnlySet<RelationType> typeSet = types is null
        ? PathQuery.AllTypes
        : types.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(t => byWire[t]).ToHashSet();
    if (!NarrationScenario.Kinds.Contains(kind)) throw new ArgumentException($"kind must be one of: {string.Join(", ", NarrationScenario.Kinds)}");
    using var host = BuildHost(admin: false);
    var path = await host.Services.GetRequiredService<PathFinder>()
        .FindAsync(new PathQuery(new Mbid(Guid.Parse(from)), new Mbid(Guid.Parse(to)), typeSet), CancellationToken.None);
    if (path.Outcome != PathOutcome.Found)
    {
        Console.Error.WriteLine($"No route: {path.Outcome}.");
        return 1;
    }

    var bundle = GroundingBundleBuilder.ForPath(path);
    using var doc = JsonDocument.Parse(bundle.Json);
    var scenario = new NarrationScenario(id, 1, kind, description ?? $"{path.Nodes[0].Name} → {path.Nodes[^1].Name}", doc.RootElement.Clone(),
        new EvalGates());
    var file = Path.Combine(files.ScenarioDir, id + ".json");
    WriteReadable(file, scenario);
    Console.WriteLine($"{file}: {path.Hops.Count} hops, input hash {bundle.InputHash[..12]}…");
    return 0;
}

// Live: one model call per scenario with the production prompt and schema; the raw output, usage and timings are stored for the offline gate.
static async Task<int> Record(EvalFiles files, string providerName, string model, string? only)
{
    var provider = providerName switch
    {
        "anthropic" => AiProvider.Anthropic,
        "openai-compatible" => AiProvider.OpenAiCompatible,
        _ => throw new ArgumentException("provider must be anthropic or openai-compatible"),
    };
    using var host = BuildHost(admin: true);
    await using var scope = host.Services.CreateAsyncScope();
    var languageModel = scope.ServiceProvider.GetRequiredService<ILanguageModel>();
    var baseUrl = provider == AiProvider.OpenAiCompatible
        ? (await scope.ServiceProvider.GetRequiredService<IAdminStore>().GetSettingsAsync(CancellationToken.None))?.Settings.OpenAiCompatibleBaseUrl
        : null;
    var failures = 0;
    foreach (var scenario in files.Scenarios().Where(s => only is null || s.Id == only))
    {
        var bundle = scenario.ToBundle();
        var request = new LanguageModelRequest(provider, model, baseUrl, NarrationPrompt.PathSystemPrompt, NarrationPrompt.PathUserPrompt(bundle.Json),
            NarrationPrompt.OutputSchema, NarrationPrompt.MaxOutputTokens);
        var output = new StringBuilder();
        var parser = new SegmentStreamParser();
        ModelUsage? usage = null;
        long? firstText = null, firstSegment = null;
        var clock = Stopwatch.StartNew();
        try
        {
            await foreach (var chunk in languageModel.StreamAsync(request, CancellationToken.None))
            {
                if (chunk is ModelUsage u) usage = u;
                if (chunk is not ModelText text) continue;
                firstText ??= clock.ElapsedMilliseconds;
                output.Append(text.Text);
                if (firstSegment is null && parser.Feed(text.Text).Any(s => s is not null && Sonstellation.Domain.Narration.EvidenceCheck.IsGrounded(s, bundle.Scope)))
                {
                    firstSegment = clock.ElapsedMilliseconds;
                }
            }
        }
        catch (LanguageModelException ex)
        {
            Console.Error.WriteLine($"{scenario.Id}: {ex.Failure} — {ex.Message}");
            failures++;
            continue;
        }

        var recording = new NarrationRecording(scenario.Id, scenario.Version, bundle.InputHash, NarrationPrompt.PathVersion, provider.WireName(), model,
            DateTimeOffset.UtcNow, output.ToString(), usage?.InputTokens ?? 0, usage?.OutputTokens ?? 0, firstText, firstSegment, clock.ElapsedMilliseconds);
        WriteReadable(Path.Combine(files.RecordingDir(NarrationPrompt.PathVersion, model), scenario.Id + ".json"), recording);
        var result = NarrationGrader.Grade(scenario, bundle, recording.Output);
        Console.WriteLine($"{scenario.Id}: {(result.Passed ? "pass" : "FAIL " + string.Join("; ", result.Failures))} · first segment {firstSegment} ms · " +
            $"total {clock.ElapsedMilliseconds} ms · {recording.InputTokens}/{recording.OutputTokens} tokens");
    }

    return failures == 0 ? 0 : 1;
}

// Files stay readable in review: indented, non-ASCII (dashes, accented names) written as is. Only for files on disk, never for HTML.
static void WriteReadable<T>(string file, T value)
{
    var options = new JsonSerializerOptions(NarrationGrader.JsonOptions) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, JsonSerializer.Serialize(value, options).ReplaceLineEndings("\n") + "\n");
}
