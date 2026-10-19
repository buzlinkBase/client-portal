using MassTransit;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Infrastructure;

/// <summary>
/// Tenant Service's purge command for one HRIS company. The portal acts only on an operator's erasure of a whole account
/// (<see cref="CompanyPurgeStage.HardDelete"/>, approved by two platform operators): the agency's clients, users, DTR, billing and files go.
/// The yearly purge of a locked account leaves the portal alone -- its billing records are the agency's own and are kept. Doesn't answer:
/// Tenant Service waits for HRIS's reply only. A failure is left to MassTransit to retry; a repeat deletes nothing more.
/// </summary>
public sealed class HrisCompanyPurgeConsumer(AgencyDataEraser eraser) : IConsumer<PurgeCompanyData>
{
    public async Task Consume(ConsumeContext<PurgeCompanyData> context)
    {
        var m = context.Message;
        if (m.Stage != CompanyPurgeStage.HardDelete || m.TenantId == Guid.Empty) return;
        await eraser.EraseAsync(m.TenantId, context.CancellationToken);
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
