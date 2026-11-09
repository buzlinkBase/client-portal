using MassTransit;
using Microsoft.Extensions.Logging;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Infrastructure;

/// <summary>
/// Tenant Service's purge command for one HRIS company. The portal acts only on an operator's erasure of a whole account
/// (<see cref="CompanyPurgeStage.HardDelete"/>, approved by two platform operators): the agency's clients, users, DTR, billing and files go.
/// The yearly purge of a locked account leaves the portal alone -- its billing records are the agency's own and are kept.
/// Answers every erasure, success or failure, marked with <see cref="SourceHeader"/>: Tenant Service finishes the erasure only once every
/// service holding the company's data has confirmed, and parks it for an operator's retry on a failure. A repeat deletes nothing more.
/// </summary>
public sealed class HrisCompanyPurgeConsumer(AgencyDataEraser eraser, ILogger<HrisCompanyPurgeConsumer> logger) : IConsumer<PurgeCompanyData>
{
    /// <summary>The header that tells Tenant Service which service answered (see <c>PurgeSources</c> in Tenant Service).</summary>
    public const string SourceHeader = "X-Purge-Source";
    public const string Source = "portal";

    public async Task Consume(ConsumeContext<PurgeCompanyData> context)
    {
        var m = context.Message;
        if (m.Stage != CompanyPurgeStage.HardDelete) return;
        if (m.TenantId == Guid.Empty)
        {
            await AnswerAsync(context, 0, "The request names no company.");
            return;
        }

        long deleted;
        try
        {
            deleted = await eraser.EraseAsync(m.TenantId, context.CancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Reported, not retried here: the operator's Retry asks again.
            logger.LogError(ex, "Erasing agency {Agency} failed", m.TenantId);
            await AnswerAsync(context, 0, $"{ex.GetType().Name}: {ex.Message}");
            return;
        }
        await AnswerAsync(context, deleted, error: null);
    }

    private static Task AnswerAsync(ConsumeContext<PurgeCompanyData> context, long deleted, string? error)
    {
        var m = context.Message;
        return context.Publish(new CompanyDataPurged
        {
            OwnerUserId = m.OwnerUserId,
            SubscriptionId = m.SubscriptionId,
            TenantId = m.TenantId,
            Stage = m.Stage,
            Succeeded = error == null,
            Error = error,
            RowsDeleted = deleted,
            CompletedAtUtc = DateTime.UtcNow,
        }, ctx =>
        {
            ctx.Headers.Set(SourceHeader, Source);
            ctx.Headers.Set("X-Tenant-ID", m.TenantId.ToString());
        }, context.CancellationToken);
    }
}

public sealed class HrisCompanyPurgeConsumerDefinition : ConsumerDefinition<HrisCompanyPurgeConsumer>
{
    public HrisCompanyPurgeConsumerDefinition()
    {
        EndpointName = "clientportal-purge-company-data";
        ConcurrentMessageLimit = 1;
    }
}
