using ClientPortal.Core.Services;
using MassTransit;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Infrastructure;

/// <summary>
/// HRIS announces every committed change to one of its clients. The portal keeps its copy in step (same id), and a client switched off or
/// deleted in HRIS loses all its users' access at once. A failure is left to MassTransit to retry: dropping the message would leave a
/// deactivated client's users signed in.
/// </summary>
public sealed class ClientChangedConsumer(IClientDirectory directory) : IConsumer<ClientChanged>
{
    public Task Consume(ConsumeContext<ClientChanged> context)
    {
        var m = context.Message;
        var deleted = string.Equals(m.ChangeType, "Deleted", StringComparison.OrdinalIgnoreCase);
        return directory.ApplyHrisChangeAsync(new HrisClientChange(m.TenantId, m.ClientId, m.Code, m.Name, m.Status, deleted), context.CancellationToken);
    }
}
