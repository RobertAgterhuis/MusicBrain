using Microsoft.AspNetCore.Http.HttpResults;

namespace Sonstellation.Api.Endpoints;

/// <summary>
/// Phase 0 has no production behaviour (brief §8): every operation exists with its contract and validation, and answers
/// 501 Not Implemented with the phase that delivers it.
/// </summary>
internal static class PhaseZero
{
    public static ProblemHttpResult NotYet(string requirement, string phase) => TypedResults.Problem(
        title: "Not implemented yet",
        detail: $"{requirement} is delivered in {phase}.",
        statusCode: StatusCodes.Status501NotImplemented,
        type: "https://sonstellation.app/problems/not-implemented");

    public static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
