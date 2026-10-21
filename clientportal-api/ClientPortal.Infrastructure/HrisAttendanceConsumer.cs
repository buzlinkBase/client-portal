using ClientPortal.Core.Models;
using ClientPortal.Core.Services.Dtr;
using MassTransit;
using Onepunch.Common.Lib.DTO;

namespace ClientPortal.Infrastructure;

/// <summary>
/// Attendance HRIS sends over the message bus: posted DTR rows to add or replace, and rows it deleted or unposted. Each message is answered with
/// what was accepted and refused (a row the agency already verified, or a date in a locked period, is refused and kept), which HRIS shows on its
/// connection screen. A failure (database down) is left to MassTransit to retry; a refused row is an answer, not a failure.
/// </summary>
public sealed class HrisAttendanceConsumer(IHrisAttendanceService attendance, TimeProvider clock) :
    IConsumer<ClientPortalAttendanceUpserted>, IConsumer<ClientPortalAttendanceRemoved>
{
    /// <summary>HRIS finds the company an answer belongs to by this header, as it does for every message it consumes.</summary>
    public const string TenantHeader = "X-Tenant-ID";

    public async Task Consume(ConsumeContext<ClientPortalAttendanceUpserted> context)
    {
        var m = context.Message;
        var result = await attendance.UpsertAsync(new HrisAttendanceUpsert(
            m.TenantId,
            m.Clients.Select(c => new ClientIngest(c.ExternalId, c.Code, c.Name)).ToList(),
            m.Sites.Select(s => new SiteIngest(s.ExternalId, s.ClientExternalId, s.Code, s.Name)).ToList(),
            m.Posts.Select(p => new PostIngest(p.ExternalId, p.SiteExternalId, p.Code, p.Name, p.Position)).ToList(),
            m.Guards.Select(g => new GuardIngest(g.ExternalId, g.ClientExternalId, g.Code, g.FullName)).ToList(),
            m.Schedules.Select(s => new ScheduleIngest(s.PostExternalId, s.WorkDate, s.ShiftName, s.RequiredHeadcount)).ToList(),
            m.Records.Select(ToIngest).ToList()), context.CancellationToken);

        await AnswerAsync(context, m.TenantId, m.BatchCode, ClientPortalAttendanceResult.Upsert, m.Part, m.Parts, m.Records.Count, result);
    }

    public async Task Consume(ConsumeContext<ClientPortalAttendanceRemoved> context)
    {
        var m = context.Message;
        var result = await attendance.RemoveAsync(m.TenantId, m.RecordExternalIds, context.CancellationToken);
        await AnswerAsync(context, m.TenantId, m.BatchCode, ClientPortalAttendanceResult.Remove, m.Part, m.Parts, m.RecordExternalIds.Count, result);
    }

    private Task AnswerAsync(ConsumeContext context, Guid tenantId, string batchCode, string operation, int part, int parts, int records, IngestResult result) =>
        context.Publish(new ClientPortalAttendanceResult
        {
            TenantId = tenantId,
            BatchCode = batchCode,
            Operation = operation,
            Part = part,
            Parts = parts,
            Records = records,
            Accepted = result.Accepted,
            Rejected = result.Rejected,
            Errors = result.Errors.Select(e => new PortalRowError(e.ExternalId, e.Error)).ToList(),
            AtUtc = clock.GetUtcNow().UtcDateTime,
        }, publish => publish.Headers.Set(TenantHeader, tenantId.ToString()), context.CancellationToken);

    private static DtrIngest ToIngest(PortalDtrRow r) => new(
        r.ExternalId, r.ClientExternalId, r.SiteExternalId, r.PostExternalId, r.GuardExternalId, r.WorkDate, r.ShiftName, r.TimeIn, r.TimeOut,
        r.BreakMinutes, r.LateMinutes, r.UndertimeMinutes, r.RegularHours, r.OvertimeHours, r.NightDiffHours, r.HolidayHours, r.OvertimeApproved,
        (r.Punches ?? []).Select(p => new PunchIngest(p.At, p.Kind)).ToList(),
        r.DayType, r.RestDayHours, r.LegalHolidayHours, r.SpecialHolidayHours, r.HolidayOvertimeHours, r.Absent, r.LeaveHours, r.LeaveType, r.LeavePaid,
        r.ScheduledStart, r.ScheduledEnd, r.ShiftKind, r.DeploymentRole, r.EventTag);
}

public sealed class HrisAttendanceConsumerDefinition : ConsumerDefinition<HrisAttendanceConsumer>
{
    public HrisAttendanceConsumerDefinition()
    {
        EndpointName = "clientportal-hris-attendance";
        // Upserts and removals share this queue and run one at a time, so the parts of a batch don't race to create the same site or guard, and
        // a removal doesn't overtake the upsert it follows.
        ConcurrentMessageLimit = 1;
    }
}
