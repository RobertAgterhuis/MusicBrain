using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Sonstellation.Api.Contracts;
using Sonstellation.Application.Ops;
using Sonstellation.Application.Ports;
using Sonstellation.Domain.Ops;
using Sonstellation.Infrastructure.Ops;

namespace Sonstellation.Api.Endpoints;

/// <summary>D-50 / ADR 0018 §6: the worker's jobs for administrators — read and ask to cancel. Mapped inside the admin group (AdminOnly, no-store).</summary>
internal static class JobEndpoints
{
    public static RouteGroupBuilder MapJobs(this RouteGroupBuilder admin)
    {
        admin.MapGet("/jobs", ListJobs).WithName("listJobs")
            .WithSummary("Recent job chains (setup, update) with each job's state and progress, newest chain first (ADR 0018).");
        admin.MapGet("/jobs/{jobId:guid}", GetJob).WithName("getJob").WithSummary("One job with its last log lines (ADR 0018).");
        admin.MapPost("/jobs/{jobId:guid}/cancel", CancelJob).WithName("cancelJob")
            .WithSummary("Ask the worker to cancel a queued or running job; the rest of its chain is cancelled with it (ADR 0018).");
        return admin;
    }

    private static async Task<Results<Ok<IReadOnlyList<JobChainDto>>, ValidationProblem>> ListJobs(
        JobService jobs, CancellationToken ct, [Range(1, JobService.MaxChains)] int chains = 10)
    {
        if (chains is < 1 or > JobService.MaxChains) return PhaseZero.Invalid(nameof(chains), $"Between 1 and {JobService.MaxChains}.");
        var list = await jobs.ListAsync(chains, ct);
        return TypedResults.Ok<IReadOnlyList<JobChainDto>>([.. list.GroupBy(j => j.ChainId).Select(ToChain)]);
    }

    private static async Task<Results<Ok<JobDetailDto>, NotFound>> GetJob(JobService jobs, Guid jobId, CancellationToken ct) =>
        await jobs.GetAsync(jobId, ct) is { } detail
            ? TypedResults.Ok(new JobDetailDto(ToDto(detail.Job),
                [.. detail.Log.Select(l => new JobLogLineDto(l.Sequence, l.At, l.Level.ToString().ToLowerInvariant(), l.Message))]))
            : TypedResults.NotFound();

    private static async Task<Results<Accepted, NotFound, ProblemHttpResult>> CancelJob(JobService jobs, Guid jobId, CancellationToken ct) =>
        await jobs.CancelAsync(jobId, ct) switch
        {
            CancelRequest.Requested => TypedResults.Accepted((string?)null),
            CancelRequest.AlreadyFinished => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "The job has already finished."),
            _ => TypedResults.NotFound(),
        };

    internal static JobChainDto ToChain(IGrouping<Guid, JobRecord> chain)
    {
        var jobs = chain.OrderBy(j => j.ChainOrder).ToList();
        var states = jobs.Select(j => j.State).ToList();
        var state = states.Contains(JobState.Failed) ? JobState.Failed
            : states.Contains(JobState.Cancelled) ? JobState.Cancelled
            : states.Contains(JobState.Running) ? JobState.Running
            : states.All(s => s == JobState.Succeeded) ? JobState.Succeeded
            : JobState.Queued;
        return new JobChainDto(chain.Key, state.Name(), jobs[0].RequestedBy, jobs.Min(j => j.CreatedAt), [.. jobs.Select(ToDto)]);
    }

    internal static JobDto ToDto(JobRecord j) => new(j.Id, j.ChainId, j.ChainOrder, j.Kind.Name(), j.Source?.Name(), j.State.Name(), j.Step,
        j.BytesDone, j.BytesTotal, j.Rows, j.Attempt, j.ErrorCode, j.RequestedBy, j.CreatedAt, j.StartedAt, j.FinishedAt, j.CancelRequestedAt is not null);
}
