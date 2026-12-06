using System.Text.Json;
using Sonstellation.Application.Evals;

namespace Sonstellation.Evals;

/// <summary>The eval set on disk: <c>evals/narration/scenarios/*.json</c> and <c>evals/narration/recordings/{prompt}/{model}/*.json</c>.</summary>
internal sealed class EvalFiles(string root)
{
    public string Root { get; } = root;

    public string ScenarioDir => Path.Combine(Root, "narration", "scenarios");

    public string RecordingDir(string promptVersion, string model) => Path.Combine(Root, "narration", "recordings", promptVersion, model);

    /// <summary>The evals folder: --evals, else the nearest "evals" folder above the working directory.</summary>
    public static EvalFiles Locate(string? explicitRoot)
    {
        if (explicitRoot is not null) return new EvalFiles(Path.GetFullPath(explicitRoot));
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "evals", "narration");
            if (Directory.Exists(candidate)) return new EvalFiles(Path.Combine(dir.FullName, "evals"));
        }

        throw new DirectoryNotFoundException("No evals/narration folder above the working directory; pass --evals <dir>.");
    }

    public IReadOnlyList<NarrationScenario> Scenarios() =>
        [.. Directory.GetFiles(ScenarioDir, "*.json").Order(StringComparer.Ordinal).Select(f => Read<NarrationScenario>(f))];

    public IReadOnlyList<(string Path, NarrationRecording Recording)> Recordings(string promptVersion)
    {
        var dir = Path.Combine(Root, "narration", "recordings", promptVersion);
        if (!Directory.Exists(dir)) return [];
        return [.. Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f => (f, Read<NarrationRecording>(f)))];
    }

    public static T Read<T>(string file) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(file), NarrationGrader.JsonOptions)
        ?? throw new InvalidDataException($"{file} is empty.");
}
