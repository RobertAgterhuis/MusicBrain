using System.Text.Json;
using Sonstellation.Application.Admin;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Admin;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Application.Ops;

/// <summary>A job with its last log lines (the admin job detail).</summary>
public sealed record JobDetail(JobRecord Job, IReadOnlyList<JobLogLine> Log);

/// <summary>
/// The public part of a job's payload (no secrets: ADR 0018 §5 puts those in the encrypted payload). <see cref="Path"/> lets an import run on
/// given files instead of the chain's download (development and tests); it is relative to the worker's data folder.
/// <see cref="AllowLargeDelete"/> with <see cref="ForVersion"/> lifts rule delete-guard-v1 for an import of exactly that release (rule
/// large-delete-override-v2); only an administrator's update request sets them.
/// </summary>
public sealed record JobPayload(string? Path = null, bool? AllowLargeDelete = null, string? ForVersion = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static JobPayload FromJson(string json) => JsonSerializer.Deserialize<JobPayload>(json, Json) ?? new JobPayload();
}

/// <summary>
/// The result a failed import stores when rule delete-guard-v1 refused it: the release it would have applied. An administrator's override is
/// bound to this release (rule large-delete-override-v2).
/// </summary>
public sealed record ImportRefusal(string RefusedVersion)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>The refusal in a job's stored result; null when there is none or it names no release.</summary>
    public static ImportRefusal? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            var refusal = JsonSerializer.Deserialize<ImportRefusal>(json, Json);
            return string.IsNullOrEmpty(refusal?.RefusedVersion) ? null : refusal;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// D-50 / ADR 0018: what the API may do with jobs — read them, ask to cancel one, and enqueue a chain. Admin only (ADR 0004 §5); the setup
/// screen of slice 4.2 enqueues through its own loopback-only path.
/// </summary>
public sealed class JobService(IJobQueue queue, ICurrentUser user, IIdGenerator ids, TimeProvider time)
{
    public const int MaxChains = 20;
    public const int LogLines = 50;

    public Task<IReadOnlyList<JobRecord>> ListAsync(int chains, CancellationToken cancellationToken)
    {
        RequireAdmin();
        return queue.ListRecentAsync(Math.Clamp(chains, 1, MaxChains), cancellationToken);
    }

    public async Task<JobDetail?> GetAsync(Guid jobId, CancellationToken cancellationToken)
    {
        RequireAdmin();
        var job = await queue.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        return job is null ? null : new JobDetail(job, await queue.GetLogAsync(jobId, LogLines, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Asks the worker to cancel; the request is audited (who, when, which job; no payload) in the same transaction (FR-110, review 4.1 L8).</summary>
    public Task<CancelRequest> CancelAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var actor = RequireAdmin();
        return queue.RequestCancelAsync(jobId, AuditEntry.JobCancelRequested(ids.NewId(), time.GetUtcNow(), actor, jobId), cancellationToken);
    }

    /// <summary>
    /// Enqueues a download-and-import chain for the given sources in rule job-chain-v1 order, ending with maintenance. Null while another chain
    /// is unfinished (one chain at a time). The delete guard cannot be lifted here: that is only possible through
    /// <see cref="DataUpdateService.RequestUpdateAsync"/>, bound to a refused release (rule large-delete-override-v2).
    /// </summary>
    public Task<Guid?> EnqueueImportChainAsync(IReadOnlyCollection<DataSource> sources, CancellationToken cancellationToken)
    {
        var actor = RequireAdmin();
        ArgumentNullException.ThrowIfNull(sources);
        var plan = JobChain.Plan(sources);
        if (plan.Count == 0) throw new ArgumentException("Name at least one source.", nameof(sources));
        var payload = new JobPayload().ToJson();
        return queue.EnqueueChainAsync([.. plan.Select(p => new NewJob(p, payload))], actor.Display, cancellationToken);
    }

    private Actor RequireAdmin()
    {
        if (!user.IsAuthenticated || !user.IsAdministrator || string.IsNullOrEmpty(user.Subject)) throw new AdminAccessDeniedException();
        return new Actor(user.Subject, user.Name);
    }
}
