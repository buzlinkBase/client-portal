using System.Security.Cryptography;
using System.Text;
using ClientPortal.Core.Abstractions;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Security;

public static class TokenHasher
{
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}

public static class ClientClaims
{
    public const string Agency = "agency";
    public const string Client = "client";
    public const string Admin = "adm";
    public const string Permission = "perm";

    /// <summary>Added by the portal itself, after the token is validated and the person is found, to mark a client user's principal.</summary>
    public const string Kind = "cp_kind";
    public const string KindClient = "client";
}

public interface IPermissionResolver
{
    Task<IReadOnlySet<PortalModule>> EnabledModulesAsync(Guid clientId, CancellationToken ct = default);
    Task<IReadOnlySet<string>> EffectiveAsync(ClientUser user, CancellationToken ct = default);
}

/// <summary>Effective permissions = (union of the user's role permissions, or everything for a Client Admin) limited to modules the agency enabled.</summary>
public sealed class PermissionResolver(IPortalDb db) : IPermissionResolver
{
    public async Task<IReadOnlySet<PortalModule>> EnabledModulesAsync(Guid clientId, CancellationToken ct = default)
    {
        var modules = await db.ModuleSwitches.Where(m => m.ClientId == clientId && m.Enabled)
            .Select(m => m.Module).ToListAsync(ct);
        return modules.ToHashSet();
    }

    public async Task<IReadOnlySet<string>> EffectiveAsync(ClientUser user, CancellationToken ct = default)
    {
        var enabled = await EnabledModulesAsync(user.ClientId, ct);
        var available = Permissions.ForModules(enabled).ToHashSet();
        if (user.IsClientAdmin)
            return available;

        var granted = await (from ur in db.UserRoles
                             join rp in db.RolePermissions on ur.RoleId equals rp.RoleId
                             where ur.UserId == user.Id
                             select rp.Permission).Distinct().ToListAsync(ct);
        return granted.Where(available.Contains).ToHashSet();
    }
}

public sealed record GrantContext(Actor Actor, Guid ClientId, IReadOnlySet<PortalModule> EnabledModules, IReadOnlyCollection<string> Permissions);

/// <summary>One link in the chain of checks a permission grant must pass.</summary>
public interface IGrantRule
{
    void Check(GrantContext ctx);
}

public sealed class KnownPermissionRule : IGrantRule
{
    public void Check(GrantContext ctx)
    {
        var unknown = ctx.Permissions.FirstOrDefault(p => !Security.Permissions.Exists(p));
        if (unknown is not null)
            throw new PortalException($"Unknown permission '{unknown}'.");
    }
}

public sealed class EnabledModuleRule : IGrantRule
{
    public void Check(GrantContext ctx)
    {
        foreach (var p in ctx.Permissions)
        {
            var module = Security.Permissions.ModuleOf(p);
            if (module != PortalModule.Access && !ctx.EnabledModules.Contains(module))
                throw new PortalException($"'{p}' belongs to a portal section that is switched off for this client.");
        }
    }
}

/// <summary>Nobody can hand out a permission they do not hold themselves (no privilege escalation).</summary>
public sealed class ActorCeilingRule : IGrantRule
{
    public void Check(GrantContext ctx)
    {
        var missing = ctx.Permissions.FirstOrDefault(p => !ctx.Actor.Has(p));
        if (missing is not null)
            throw new PortalException($"You cannot grant '{missing}' because you do not hold it.", 403);
    }
}

public sealed class GrantGuard(IEnumerable<IGrantRule> rules)
{
    private readonly IReadOnlyList<IGrantRule> _rules = rules.ToList();

    public static GrantGuard Default() => new([new KnownPermissionRule(), new EnabledModuleRule(), new ActorCeilingRule()]);

    public void Ensure(GrantContext ctx)
    {
        foreach (var rule in _rules)
            rule.Check(ctx);
    }
}
