using ClientPortal.Core.Security;
using MassTransit;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Infrastructure;

/// <summary>
/// Tenant Service announces every committed change to what a person may do in a client. Dropping the remembered answer for that person (and
/// client) makes the change apply on their very next request instead of when the answer would have expired.
/// </summary>
public sealed class ClientMembershipChangedConsumer(ClientAccessCache cache) : IConsumer<ClientMembershipChanged>
{
    public Task Consume(ConsumeContext<ClientMembershipChanged> context)
    {
        cache.Invalidate(context.Message.UserId, context.Message.ClientEntityId);
        return Task.CompletedTask;
    }
}
