using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Models;

public sealed record DtrQuery(
    Guid? ClientId, DateOnly From, DateOnly To, Guid? SiteId, Guid? PostId, string? Shift, string? Guard, int Page = 1, int PageSize = 50);

public sealed record AnomalyDto(AnomalyType Type, string? Detail, bool Blocking);
public sealed record PunchDto(DateTime At, string Kind);
public sealed record FlagDto(Guid Id, string UserName, string Comment, DateTime At, bool Resolved);

public sealed record DtrRowDto(
    Guid Id, DateOnly WorkDate, Guid SiteId, string SiteName, Guid PostId, string PostName, Guid GuardId, string GuardName, string ShiftName,
    DateTime? TimeIn, DateTime? TimeOut, int BreakMinutes, int LateMinutes, int UndertimeMinutes,
    decimal RegularHours, decimal OvertimeHours, decimal NightDiffHours, decimal HolidayHours,
    DtrStatus Status, IReadOnlyList<AnomalyDto> Anomalies, IReadOnlyList<FlagDto> Flags,
    string DayType = DtrDayTypes.Regular, bool Absent = false, decimal LeaveHours = 0, string? LeaveType = null, string? DeploymentRole = null, string? EventTag = null);

public sealed record DtrTotals(decimal Regular, decimal Overtime, decimal NightDiff, decimal Holiday, int Records, int Anomalies);
public sealed record DtrPage(IReadOnlyList<DtrRowDto> Rows, int Total, DtrTotals Totals);

public enum StaffingStatus
{
    Ok = 0,
    Short = 1,
    Over = 2,
}

public sealed record HeadcountRow(
    DateOnly WorkDate, Guid SiteId, string SiteName, Guid PostId, string PostName, string ShiftName, int Required, int Actual, StaffingStatus Status);

public sealed record VerifyPeriodRequest(Guid? ClientId, DateOnly From, DateOnly To, Guid? SiteId);
public sealed record PeriodDto(
    Guid Id, Guid ClientId, Guid? SiteId, DateOnly From, DateOnly To, PeriodStatus Status, string VerifiedBy, DateTime VerifiedAt,
    string? SignedOffBy, DateTime? SignedOffAt);

public sealed record FlagRequest(string Comment);

public sealed record ClientFlagDto(
    Guid Id, Guid RecordId, DateOnly WorkDate, string GuardName, string SiteName, string UserName, string Comment, DateTime At, bool Resolved);

/// <summary>Why a period cannot be verified yet: lines that still need the source to fix them.</summary>
public sealed record BlockingRecord(Guid RecordId, DateOnly WorkDate, string GuardName, AnomalyType Type);
