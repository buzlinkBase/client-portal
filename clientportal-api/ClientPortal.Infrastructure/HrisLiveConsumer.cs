using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Live;
using MassTransit;
using Microsoft.Extensions.Logging;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Infrastructure;

/// <summary>
/// HRIS's live feed: punches as they are saved, and the manning planned for the coming days. Nothing is answered (live data is only for
/// monitoring); refused rows are logged. A failure (database down) is left to MassTransit to retry.
/// </summary>
public sealed class HrisLiveConsumer(IHrisLiveService live, ILogger<HrisLiveConsumer> logger) :
    IConsumer<ClientPortalPunchesRecorded>, IConsumer<ClientPortalManningPublished>
{
    public async Task Consume(ConsumeContext<ClientPortalPunchesRecorded> context)
    {
        var m = context.Message;
        var result = await live.RecordPunchesAsync(new HrisPunchBatch(
            m.TenantId, Clients(m.Clients), Sites(m.Sites), Posts(m.Posts), Guards(m.Guards),
            m.Punches.Select(p => new LivePunchIngest(p.ExternalId, p.ClientExternalId, p.SiteExternalId, p.PostExternalId, p.GuardExternalId, p.At, p.Source, p.Device))
                .ToList()), context.CancellationToken);
        Log("punches", m.TenantId, result);
    }

    public async Task Consume(ConsumeContext<ClientPortalManningPublished> context)
    {
        var m = context.Message;
        var result = await live.ApplyManningAsync(new HrisManning(
            m.TenantId, m.From, m.To, Clients(m.Clients), Sites(m.Sites), Posts(m.Posts), Guards(m.Guards),
            m.Shifts.Select(s => new ShiftPlanIngest(s.PostExternalId, s.WorkDate, s.ShiftName, s.Start, s.End, s.RequiredHeadcount)).ToList(),
            m.Assignments.Select(a => new AssignmentIngest(a.PostExternalId, a.GuardExternalId, a.Role, a.From, a.To, a.EventTag)).ToList()), context.CancellationToken);
        Log("manning", m.TenantId, result);
    }

    private void Log(string what, Guid tenantId, IngestResult result)
    {
        if (result.Errors.Count > 0)
            logger.LogWarning("HRIS live {What} for company {Tenant}: {Accepted} accepted, {Rejected} refused; first: {Error}",
                what, tenantId, result.Accepted, result.Rejected, result.Errors[0].Error);
    }

    private static List<ClientIngest> Clients(IEnumerable<PortalClientRow> rows) => rows.Select(c => new ClientIngest(c.ExternalId, c.Code, c.Name)).ToList();

    private static List<SiteIngest> Sites(IEnumerable<PortalSiteRow> rows) => rows.Select(s => new SiteIngest(s.ExternalId, s.ClientExternalId, s.Code, s.Name)).ToList();

    private static List<PostIngest> Posts(IEnumerable<PortalPostRow> rows) =>
        rows.Select(p => new PostIngest(p.ExternalId, p.SiteExternalId, p.Code, p.Name, p.Position)).ToList();

    private static List<GuardIngest> Guards(IEnumerable<PortalGuardRow> rows) =>
        rows.Select(g => new GuardIngest(g.ExternalId, g.ClientExternalId, g.Code, g.FullName)).ToList();
}

public sealed class HrisLiveConsumerDefinition : ConsumerDefinition<HrisLiveConsumer>
{
    public HrisLiveConsumerDefinition()
    {
        EndpointName = "clientportal-hris-live";
        // One at a time, so two messages don't race to create the same site or guard.
        ConcurrentMessageLimit = 1;
    }
}
