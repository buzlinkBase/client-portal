using ClientPortal.Core.Abstractions;
using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services;

/// <summary>
/// Everything a brand-new client needs here before anyone can use it: its module switches. (Its roles are Tenant Service's: the built-in
/// ones are the same for every client and a client's own are made there.)
/// </summary>
public static class ClientProvisioner
{
    public static readonly PortalModule[] DefaultModules =
        [PortalModule.TimeLogs, PortalModule.Invoicing, PortalModule.Payments, PortalModule.Disputes, PortalModule.Reports, PortalModule.NoticeBoard];

    public static void Seed(IPortalDb db, Client client, IEnumerable<PortalModule>? enabledModules, DateTime now)
    {
        var enabled = (enabledModules ?? DefaultModules).ToHashSet();
        foreach (var module in Enum.GetValues<PortalModule>().Where(m => m != PortalModule.Access))
            db.ModuleSwitches.Add(new ModuleSwitch { AgencyId = client.AgencyId, ClientId = client.Id, Module = module, Enabled = enabled.Contains(module), CreatedAt = now, UpdatedAt = now });
    }
}
