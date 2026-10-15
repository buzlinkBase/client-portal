using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClientPortal.Core.Services;

/// <summary>A person whose effective permissions differ between the old tables and Tenant Service. <see cref="Lost"/> they had and no longer do.</summary>
public sealed record MigrationMismatch(string Email, IReadOnlyList<string> Lost, IReadOnlyList<string> Gained);

public sealed record ClientMigration(
    Guid ClientId,
    string Code,
    string Name,
    int CustomRoles,
    int MembersFound,
    int MembersImported,
    int InvitationsReissued,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<MigrationMismatch> Mismatches);

public sealed record MigrationReport(bool DryRun, IReadOnlyList<ClientMigration> Clients)
{
    /// <summary>True when nothing needs a person's attention: no warnings and nobody's permissions changed.</summary>
    public bool Clean => Clients.All(c => c.Warnings.Count == 0 && c.Mismatches.Count == 0);
}

public interface IAccessMigrationService
{
    /// <summary>
    /// Moves clients' people, custom roles and waiting invitations from the portal's old tables to Tenant Service. With
    /// <paramref name="dryRun"/> nothing is sent anywhere: it only reports what would be. Repeatable.
    /// </summary>
    Task<MigrationReport> MigrateAsync(Actor actor, Guid? clientId, bool dryRun, CancellationToken ct = default);

    /// <summary>Compares what each person could do under the old tables with what Tenant Service now says, and reports every difference. Changes nothing.</summary>
    Task<MigrationReport> VerifyAsync(Actor actor, Guid? clientId, CancellationToken ct = default);
}

/// <summary>
/// The one-time move of access from the portal's own tables (users, roles, role assignments, invitations) to Tenant Service and Auth Service.
/// The old tables are only read, never changed except to retire the invitations that have been re-sent, so the move can be repeated and,
/// until the old tables are dropped, checked again at any time.
///
/// What cannot move is reported, never dropped quietly. The ones to expect: someone with no role at all (they could sign in and see nothing;
/// Tenant Service needs at least one role, so they are not brought over until given one) and a custom role with a permission the portal no
/// longer knows.
/// </summary>
public sealed class AccessMigrationService(
    IPortalDb db, ITenantAccess tenant, IInvitations invitations, ClientAccessCache cache, TimeProvider clock) : IAccessMigrationService
{
    public async Task<MigrationReport> MigrateAsync(Actor actor, Guid? clientId, bool dryRun, CancellationToken ct = default)
    {
        var results = new List<ClientMigration>();
        foreach (var client in await ClientsAsync(actor, clientId, ct))
        {
            var legacy = await LoadAsync(client, ct);
            var warnings = legacy.Warnings.ToList();

            if (dryRun)
            {
                results.Add(new ClientMigration(client.Id, client.Code, client.Name, legacy.CustomRoles.Count, legacy.UsersWithLogin.Count,
                    legacy.Members.Count, legacy.PendingInvites.Count, warnings, []));
                continue;
            }

            await tenant.UpsertClientAsync(client.AgencyId, client.Id, client.ExternalId, client.Name, client.IsActive, ct);
            var imported = await tenant.ImportClientAsync(client.Id, legacy.CustomRoles, legacy.Members, ct);
            warnings.AddRange(imported.Warnings);
            cache.InvalidateClient(client.Id);

            var reissued = await ReissueInvitationsAsync(actor, client, legacy, warnings, ct);
            var mismatches = await CompareAsync(client, legacy, ct);
            results.Add(new ClientMigration(client.Id, client.Code, client.Name, legacy.CustomRoles.Count, legacy.UsersWithLogin.Count,
                imported.MembersGranted, reissued, warnings, mismatches));
        }
        return new MigrationReport(dryRun, results);
    }

    public async Task<MigrationReport> VerifyAsync(Actor actor, Guid? clientId, CancellationToken ct = default)
    {
        var results = new List<ClientMigration>();
        foreach (var client in await ClientsAsync(actor, clientId, ct))
        {
            var legacy = await LoadAsync(client, ct);
            results.Add(new ClientMigration(client.Id, client.Code, client.Name, legacy.CustomRoles.Count, legacy.UsersWithLogin.Count,
                legacy.Members.Count, legacy.PendingInvites.Count, legacy.Warnings, await CompareAsync(client, legacy, ct)));
        }
        return new MigrationReport(true, results);
    }

    // ---- reading the old tables ----------------------------------------------------------------------------------

    private async Task<List<Client>> ClientsAsync(Actor actor, Guid? clientId, CancellationToken ct)
    {
        if (!actor.IsAgency)
            throw new PortalException("Agency access required.", 403);
        _ = actor.Account;

        var clients = await db.Clients.Where(c => c.AgencyId == actor.AgencyId && (clientId == null || c.Id == clientId)).OrderBy(c => c.Name).ToListAsync(ct);
        if (clientId is not null && clients.Count == 0)
            throw new PortalException("Client not found.", 404);
        return clients;
    }

    private sealed record Legacy(
        IReadOnlyList<LegacyRole> CustomRoles,
        IReadOnlyList<LegacyMember> Members,
        IReadOnlyList<ClientUser> UsersWithLogin,
        IReadOnlyDictionary<Guid, IReadOnlySet<string>> EffectiveByUser,
        IReadOnlyList<(ClientUser User, IReadOnlyList<string> RoleNames)> PendingInvites,
        IReadOnlyList<string> Warnings);

    private async Task<Legacy> LoadAsync(Client client, CancellationToken ct)
    {
        var warnings = new List<string>();
        var now = clock.GetUtcNow().UtcDateTime;
        var roles = await db.Roles.Include(r => r.Permissions).Where(r => r.ClientId == client.Id).ToListAsync(ct);
        var users = await db.Users.Where(u => u.ClientId == client.Id).ToListAsync(ct);
        var userIds = users.Select(u => u.Id).ToList();
        var assignments = await db.UserRoles.Where(r => userIds.Contains(r.UserId)).ToListAsync(ct);
        var live = await db.Invites.Where(i => i.ClientId == client.Id && i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now)
            .Select(i => i.UserId).Distinct().ToListAsync(ct);
        var enabled = await db.ModuleSwitches.Where(m => m.ClientId == client.Id && m.Enabled).Select(m => m.Module).ToListAsync(ct);
        var available = Permissions.ForModules(enabled.ToHashSet()).ToHashSet();

        var customRoles = new List<LegacyRole>();
        foreach (var role in roles.Where(r => !r.IsBuiltIn))
        {
            var codes = new List<string>();
            foreach (var key in role.Permissions.Select(p => p.Permission).Distinct())
            {
                if (Permissions.Exists(key))
                    codes.Add(PermissionCodes.ToCode(key));
                else
                    warnings.Add($"Role '{role.Name}': permission '{key}' no longer exists, so it was left out.");
            }
            customRoles.Add(new LegacyRole(role.Name, role.Description, codes));
        }

        var members = new List<LegacyMember>();
        var effective = new Dictionary<Guid, IReadOnlySet<string>>();
        var pending = new List<(ClientUser, IReadOnlyList<string>)>();
        foreach (var user in users)
        {
            var held = assignments.Where(a => a.UserId == user.Id).Select(a => roles.FirstOrDefault(r => r.Id == a.RoleId)).Where(r => r is not null).Select(r => r!).ToList();
            var names = held.Select(r => r.Name).ToList();
            if (user.IsClientAdmin)
                names.Add(TenantRoleNames.ClientAdmin);

            if (user.AuthUserId is null)
            {
                // Never accepted. A waiting invitation is sent again from Auth Service; one that lapsed is not.
                if (user.IsActive && live.Contains(user.Id))
                {
                    if (names.Count > 0)
                        pending.Add((user, names));
                    else
                        warnings.Add($"{user.Email} has a waiting invitation but no role, so it was not sent again.");
                }
                continue;
            }

            // What they could do before, as the old sign-in worked it out: a Client Admin has everything the client's sections allow.
            effective[user.Id] = user.IsActive && client.IsActive
                ? user.IsClientAdmin ? available : held.SelectMany(r => r.Permissions.Select(p => p.Permission)).Where(available.Contains).ToHashSet()
                : new HashSet<string>();

            if (names.Count == 0)
            {
                warnings.Add($"{user.Email} holds no role, so they are not brought over (they could sign in but do nothing). Give them a role in Tenant Service to let them in.");
                continue;
            }
            members.Add(new LegacyMember(user.AuthUserId.Value, user.Email, user.FullName, user.IsActive, names.Distinct().ToList()));
        }

        return new Legacy(customRoles, members, users.Where(u => u.AuthUserId is not null).ToList(), effective, pending, warnings);
    }

    // ---- invitations ---------------------------------------------------------------------------------------------

    private async Task<int> ReissueInvitationsAsync(Actor actor, Client client, Legacy legacy, List<string> warnings, CancellationToken ct)
    {
        if (legacy.PendingInvites.Count == 0)
            return 0;

        var roleIds = (await tenant.ListRolesAsync(actor.Account, client.Id, ct)).GroupBy(r => r.Name).ToDictionary(g => g.Key, g => g.First().Id);
        var alreadyWaiting = (await invitations.ListPendingAsync(client.Id, ct)).Select(i => i.Email.ToLowerInvariant()).ToHashSet();
        var now = clock.GetUtcNow().UtcDateTime;
        var sent = 0;

        foreach (var (user, names) in legacy.PendingInvites)
        {
            var ids = names.Where(roleIds.ContainsKey).Select(n => roleIds[n]).Distinct().ToList();
            if (ids.Count == 0)
            {
                warnings.Add($"{user.Email}: none of their roles exist in Tenant Service, so the invitation was not sent again.");
                continue;
            }

            if (!alreadyWaiting.Contains(user.Email.ToLowerInvariant()))
            {
                try
                {
                    await invitations.InviteAsync(actor.Account, client.Id, user.Email, user.FullName, ids, ct);
                    sent++;
                }
                catch (PortalException ex)
                {
                    warnings.Add($"{user.Email}: the invitation could not be sent again: {ex.Message}");
                    continue;
                }
            }

            // The old link no longer works anywhere; retire it so a second run doesn't pick this person up again.
            foreach (var old in await db.Invites.Where(i => i.UserId == user.Id && i.AcceptedAt == null && i.RevokedAt == null).ToListAsync(ct))
                old.RevokedAt = now;
        }

        await db.SaveChangesAsync(ct);
        return sent;
    }

    // ---- checking ------------------------------------------------------------------------------------------------

    private async Task<IReadOnlyList<MigrationMismatch>> CompareAsync(Client client, Legacy legacy, CancellationToken ct)
    {
        var enabled = await db.ModuleSwitches.Where(m => m.ClientId == client.Id && m.Enabled).Select(m => m.Module).ToListAsync(ct);
        var available = Permissions.ForModules(enabled.ToHashSet()).ToHashSet();
        var mismatches = new List<MigrationMismatch>();

        foreach (var user in legacy.UsersWithLogin)
        {
            var before = legacy.EffectiveByUser[user.Id];
            var info = await tenant.ResolveAsync(user.AuthUserId!.Value, client.Id, ct);
            var after = info is { IsActive: true }
                ? (info.IsClientAdmin ? available : PermissionCodes.ToKeys(info.Permissions).Where(available.Contains).ToHashSet())
                : new HashSet<string>();

            var lost = before.Except(after).Order().ToList();
            var gained = after.Except(before).Order().ToList();
            if (lost.Count > 0 || gained.Count > 0)
                mismatches.Add(new MigrationMismatch(user.Email, lost, gained));
        }
        return mismatches;
    }
}
