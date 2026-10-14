using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;

namespace ClientPortal.Core.Services;

/// <summary>Everything a brand-new client needs before anyone can use it: module switches and the built-in roles.</summary>
public static class ClientProvisioner
{
    public static readonly PortalModule[] DefaultModules =
        [PortalModule.TimeLogs, PortalModule.Invoicing, PortalModule.Payments, PortalModule.Disputes, PortalModule.Reports, PortalModule.NoticeBoard];

    public static void Seed(IPortalDb db, Client client, IEnumerable<PortalModule>? enabledModules, DateTime now)
    {
        var enabled = (enabledModules ?? DefaultModules).ToHashSet();
        foreach (var module in Enum.GetValues<PortalModule>().Where(m => m != PortalModule.Access))
            db.ModuleSwitches.Add(new ModuleSwitch { AgencyId = client.AgencyId, ClientId = client.Id, Module = module, Enabled = enabled.Contains(module), CreatedAt = now, UpdatedAt = now });

        foreach (var built in BuiltInRoles.All)
        {
            var role = new ClientRole
            {
                AgencyId = client.AgencyId, ClientId = client.Id, Name = built.Name, Description = built.Description,
                IsBuiltIn = true, CreatedAt = now, UpdatedAt = now,
            };
            foreach (var key in built.Permissions)
                role.Permissions.Add(new ClientRolePermission { AgencyId = client.AgencyId, RoleId = role.Id, Permission = key, CreatedAt = now, UpdatedAt = now });
            db.Roles.Add(role);
        }
    }
}
