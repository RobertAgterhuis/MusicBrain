using Sonstellation.Application.Ports;
using Sonstellation.Domain.Narration;

namespace Sonstellation.Application.Narration;

/// <summary>NFR-08 / ADR 0007 §7: how a model call is settled in the ledger, the same for narrations and NL questions.</summary>
public static class ModelCallSettlement
{
    // CancellationToken.None: settled even when the request was cancelled. Only a call that provably never left (no credential, endpoint
    // refused) is released; once the request may have reached the provider it counts against the quota and costs at least its input
    // (security review 2026-12-05, H1).
    public static async Task SettleAsync(IAiUsageLedger ledger, Guid requestId, ModelPrice? price, ModelUsage? usage, bool usageIsFinal, decimal? reservation, bool receivedText,
        bool nothingSent, long estimatedInput)
    {
        if (usage is not null && usageIsFinal && price is not null)
        {
            await ledger.SettleAsync(requestId, usage, price.Cost(usage.InputTokens, usage.OutputTokens), CancellationToken.None)
                .ConfigureAwait(false);
        }
        else if (nothingSent && usage is null)
        {
            await ledger.ReleaseAsync(requestId, CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            // No final count (client left, stream broke off): never under-count. The whole reservation once text arrived (output was being
            // generated), else the estimated input; and never less than what the provider had already reported.
            var reported = usage is not null ? price?.Cost(usage.InputTokens, usage.OutputTokens) ?? 0m : 0m;
            var floor = receivedText ? reservation ?? 0m : price?.Cost(estimatedInput, 0) ?? 0m;
            await ledger.SettleAsync(requestId, usage ?? new ModelUsage(0, 0), Math.Max(reported, floor), CancellationToken.None)
                .ConfigureAwait(false);
        }
    }
}
