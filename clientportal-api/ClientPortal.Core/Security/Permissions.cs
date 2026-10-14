using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Security;

public sealed record PermissionDef(string Key, PortalModule Module, string Description);

/// <summary>Single source of truth for every permission a client role can carry.</summary>
public static class Permissions
{
    public const string UsersView = "users:view";
    public const string UsersInvite = "users:invite";
    public const string UsersAssignRoles = "users:assign-roles";
    public const string UsersManage = "users:manage";
    public const string RolesManage = "roles:manage";

    public const string TimeLogsView = "timelogs:view";
    public const string TimeLogsReview = "timelogs:review";
    public const string TimeLogsSignoff = "timelogs:signoff";
    public const string TimeLogsExport = "timelogs:export";

    public const string InvoicesView = "invoices:view";
    public const string InvoicesDownload = "invoices:download";
    public const string PaymentsView = "payments:view";
    public const string PaymentsSubmitProof = "payments:submitproof";
    public const string DisputesView = "disputes:view";
    public const string DisputesCreate = "disputes:create";
    public const string ReportsView = "reports:view";
    public const string ManpowerRequest = "manpower:request";
    public const string VaultView = "vault:view";
    public const string RatingsSubmit = "ratings:submit";
    public const string NoticesView = "notices:view";

    public static readonly IReadOnlyList<PermissionDef> All =
    [
        new(UsersView, PortalModule.Access, "View portal users"),
        new(UsersInvite, PortalModule.Access, "Invite new users"),
        new(UsersAssignRoles, PortalModule.Access, "Assign roles and sites to users"),
        new(UsersManage, PortalModule.Access, "Edit, deactivate and reset users"),
        new(RolesManage, PortalModule.Access, "Create and edit custom roles"),
        new(TimeLogsView, PortalModule.TimeLogs, "View time logs of assigned sites"),
        new(TimeLogsReview, PortalModule.TimeLogs, "Review and flag time logs"),
        new(TimeLogsSignoff, PortalModule.TimeLogs, "Sign off verified time logs"),
        new(TimeLogsExport, PortalModule.TimeLogs, "Export time logs"),
        new(InvoicesView, PortalModule.Invoicing, "View invoices and balances"),
        new(InvoicesDownload, PortalModule.Invoicing, "Download invoices and DTR summaries"),
        new(PaymentsView, PortalModule.Payments, "View payment history"),
        new(PaymentsSubmitProof, PortalModule.Payments, "Upload proof of payment"),
        new(DisputesView, PortalModule.Disputes, "View billing disputes"),
        new(DisputesCreate, PortalModule.Disputes, "Raise billing disputes"),
        new(ReportsView, PortalModule.Reports, "View reports"),
        new(ManpowerRequest, PortalModule.Manpower, "Request extra guards or schedule changes"),
        new(VaultView, PortalModule.DocumentVault, "View and download guard documents"),
        new(RatingsSubmit, PortalModule.Ratings, "Submit service ratings"),
        new(NoticesView, PortalModule.NoticeBoard, "View notice board"),
    ];

    private static readonly Dictionary<string, PermissionDef> ByKey = All.ToDictionary(p => p.Key);

    public static bool Exists(string key) => ByKey.ContainsKey(key);

    public static PortalModule ModuleOf(string key) => ByKey[key].Module;

    /// <summary>Permissions available given the modules the agency switched on (Access is always on).</summary>
    public static IEnumerable<string> ForModules(IReadOnlySet<PortalModule> enabled) =>
        All.Where(p => p.Module == PortalModule.Access || enabled.Contains(p.Module)).Select(p => p.Key);
}

public sealed record BuiltInRole(string Name, string Description, string[] Permissions);

public static class BuiltInRoles
{
    public static readonly IReadOnlyList<BuiltInRole> All =
    [
        new("Client Executive", "Oversight of time logs, billing and reports",
        [
            Permissions.UsersView, Permissions.TimeLogsView, Permissions.TimeLogsReview, Permissions.TimeLogsSignoff,
            Permissions.TimeLogsExport, Permissions.InvoicesView, Permissions.InvoicesDownload, Permissions.PaymentsView,
            Permissions.DisputesView, Permissions.ReportsView, Permissions.NoticesView, Permissions.RatingsSubmit,
        ]),
        new("Finance Manager", "Invoices, payments and disputes",
        [
            Permissions.InvoicesView, Permissions.InvoicesDownload, Permissions.PaymentsView, Permissions.PaymentsSubmitProof,
            Permissions.DisputesView, Permissions.DisputesCreate, Permissions.ReportsView, Permissions.TimeLogsView,
        ]),
        new("Site Supervisor", "Reviews time logs of assigned sites",
        [
            Permissions.TimeLogsView, Permissions.TimeLogsReview, Permissions.TimeLogsSignoff, Permissions.TimeLogsExport,
            Permissions.ManpowerRequest, Permissions.VaultView, Permissions.NoticesView, Permissions.RatingsSubmit,
        ]),
    ];
}
