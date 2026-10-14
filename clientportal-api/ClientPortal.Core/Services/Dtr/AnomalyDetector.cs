using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services.Dtr;

/// <summary>One check a time record is put through before it can be billed.</summary>
public interface IAnomalyRule
{
    /// <summary>Returns a description when the record trips this rule, otherwise null.</summary>
    (AnomalyType Type, string? Detail)? Check(DtrRecord record);
}

public sealed class MissingTimeOutRule : IAnomalyRule
{
    public (AnomalyType, string?)? Check(DtrRecord r) => r.TimeIn is not null && r.TimeOut is null ? (AnomalyType.MissingTimeOut, "No time-out recorded.") : null;
}

public sealed class MissingTimeInRule : IAnomalyRule
{
    public (AnomalyType, string?)? Check(DtrRecord r) => r.TimeOut is not null && r.TimeIn is null ? (AnomalyType.MissingTimeIn, "No time-in recorded.") : null;
}

public sealed class DuplicatePunchRule : IAnomalyRule
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(2);

    public (AnomalyType, string?)? Check(DtrRecord r)
    {
        foreach (var group in r.Punches.GroupBy(p => p.Kind))
        {
            var ordered = group.OrderBy(p => p.At).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                if (ordered[i].At - ordered[i - 1].At <= Window)
                    return (AnomalyType.DuplicatePunch, $"Two '{group.Key}' punches within {Window.TotalMinutes:0} minutes.");
            }
        }
        return null;
    }
}

public sealed class UnapprovedOvertimeRule : IAnomalyRule
{
    public (AnomalyType, string?)? Check(DtrRecord r) =>
        r.OvertimeHours > 0 && !r.OvertimeApproved ? (AnomalyType.UnapprovedOvertime, $"{r.OvertimeHours:0.##} overtime hours without approval.") : null;
}

public sealed class TardinessRule : IAnomalyRule
{
    public (AnomalyType, string?)? Check(DtrRecord r) => r.LateMinutes > 0 ? (AnomalyType.Tardiness, $"{r.LateMinutes} minutes late.") : null;
}

public sealed class UndertimeRule : IAnomalyRule
{
    public (AnomalyType, string?)? Check(DtrRecord r) => r.UndertimeMinutes > 0 ? (AnomalyType.Undertime, $"{r.UndertimeMinutes} minutes undertime.") : null;
}

public sealed class AnomalyDetector(IEnumerable<IAnomalyRule> rules)
{
    private readonly IReadOnlyList<IAnomalyRule> _rules = rules.ToList();

    public static AnomalyDetector Default() => new(
    [
        new MissingTimeOutRule(), new MissingTimeInRule(), new DuplicatePunchRule(),
        new UnapprovedOvertimeRule(), new TardinessRule(), new UndertimeRule(),
    ]);

    /// <summary>Anomalies that make a record unfit for billing until the source corrects it.</summary>
    public static bool IsBlocking(AnomalyType type) => type is AnomalyType.MissingTimeOut or AnomalyType.MissingTimeIn or AnomalyType.DuplicatePunch;

    public IReadOnlyList<(AnomalyType Type, string? Detail)> Detect(DtrRecord record) =>
        _rules.Select(r => r.Check(record)).Where(x => x is not null).Select(x => x!.Value).ToList();
}
