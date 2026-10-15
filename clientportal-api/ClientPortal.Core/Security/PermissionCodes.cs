namespace ClientPortal.Core.Security;

/// <summary>
/// The portal's permission keys (<see cref="Permissions"/>) and Tenant Service's codes for the same permissions. Tenant Service
/// stores what each client role grants as codes ("clientportal:Users:View"); everything in the portal keeps checking the keys it always
/// has ("users:view"), so this is the one place the two meet.
/// </summary>
public static class PermissionCodes
{
    private static readonly IReadOnlyDictionary<string, string> CodeByKey = new Dictionary<string, string>
    {
        [Permissions.UsersView] = "clientportal:Users:View",
        [Permissions.UsersInvite] = "clientportal:Users:Invite",
        [Permissions.UsersAssignRoles] = "clientportal:Users:AssignRoles",
        [Permissions.UsersManage] = "clientportal:Users:Manage",
        [Permissions.RolesManage] = "clientportal:Roles:Manage",
        [Permissions.TimeLogsView] = "clientportal:Time Logs:View",
        [Permissions.TimeLogsReview] = "clientportal:Time Logs:Review",
        [Permissions.TimeLogsSignoff] = "clientportal:Time Logs:SignOff",
        [Permissions.TimeLogsExport] = "clientportal:Time Logs:Export",
        [Permissions.InvoicesView] = "clientportal:Invoices:View",
        [Permissions.InvoicesDownload] = "clientportal:Invoices:Download",
        [Permissions.PaymentsView] = "clientportal:Payments:View",
        [Permissions.PaymentsSubmitProof] = "clientportal:Payments:SubmitProof",
        [Permissions.DisputesView] = "clientportal:Disputes:View",
        [Permissions.DisputesCreate] = "clientportal:Disputes:Create",
        [Permissions.ReportsView] = "clientportal:Reports:View",
        [Permissions.ManpowerRequest] = "clientportal:Manpower:Request",
        [Permissions.VaultView] = "clientportal:Document Vault:View",
        [Permissions.RatingsSubmit] = "clientportal:Ratings:Submit",
        [Permissions.NoticesView] = "clientportal:Notices:View",
    };

    private static readonly IReadOnlyDictionary<string, string> KeyByCode =
        CodeByKey.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);

    public static string ToCode(string key) =>
        CodeByKey.TryGetValue(key, out var code) ? code : throw new KeyNotFoundException($"No Tenant Service code for permission '{key}'.");

    /// <summary>The portal's key for a Tenant Service code, or null for a code the portal doesn't know (a newer catalog entry).</summary>
    public static string? ToKey(string code) => KeyByCode.TryGetValue(code, out var key) ? key : null;

    /// <summary>The keys for these codes; codes the portal doesn't know are left out.</summary>
    public static IEnumerable<string> ToKeys(IEnumerable<string> codes) =>
        codes.Select(ToKey).Where(k => k is not null).Select(k => k!);
}
