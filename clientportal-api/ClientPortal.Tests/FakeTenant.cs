using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;

namespace ClientPortal.Tests;

/// <summary>
/// Stands in for Tenant Service and for AuthApi's client-user invitations: who belongs to each client, their roles, and invitations that become
/// memberships when accepted. It applies the rules the real services enforce (no editing yourself, a client keeps a Client Admin, nobody grants
/// what they lack, built-in roles are fixed) with the real services' refusal status, so the portal's handling of a refusal can be tested; the
/// rules themselves are tested where they live.
/// </summary>
public sealed class FakeTenant(FakeIdentity identity) : ITenantAccess, IInvitations
{
    private sealed record Role(Guid Id, string Name, string Description, bool System, Guid? ClientId, HashSet<string> Codes);

    private sealed class Member
    {
        public Guid MembershipId { get; init; } = Guid.NewGuid();
        public Guid Account { get; init; }
        public Guid ClientId { get; init; }
        public string Email { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public HashSet<Guid> Roles { get; set; } = [];
        public bool Active { get; set; } = true;
    }

    private sealed class Invite
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid ClientId { get; init; }
        public string Email { get; init; } = string.Empty;
        public string? Name { get; init; }
        public List<Guid> RoleIds { get; init; } = [];
        public string Token { get; set; } = string.Empty;
        public DateTime Expires { get; set; }
        public DateTime SentAt { get; init; } = DateTime.UtcNow;
        public bool Accepted { get; set; }
    }

    private readonly Dictionary<Guid, (Guid Agency, string Name, bool Active)> _clients = [];
    private readonly List<Role> _roles = [];
    private readonly List<Member> _members = [];
    private readonly List<Invite> _invites = [];
    private readonly Dictionary<string, Guid> _permissionIds = Permissions.All.ToDictionary(p => PermissionCodes.ToCode(p.Key), _ => Guid.NewGuid());
    private int _tokens;

    /// <summary>Accounts that are staff of the company running the portal: allowed to act on any of its clients.</summary>
    public HashSet<Guid> AgencyAccounts { get; } = [];

    /// <summary>The token in the most recent invitation email, as the person would find it in their link.</summary>
    public string LastToken => _invites[^1].Token;

    public int InvitationsSent { get; private set; }

    public int UpsertCalls { get; private set; }

    /// <summary>Tenant Service cannot be reached: reads answer 503 as the real client does.</summary>
    public bool Outage { get; set; }

    private void CheckUp()
    {
        if (Outage)
            throw new PortalException("Users and roles are temporarily unavailable. Please try again shortly.", 503);
    }

    private void EnsureBuiltIns()
    {
        if (_roles.Count > 0)
            return;
        _roles.Add(new(Guid.NewGuid(), TenantRoleNames.ClientAdmin, "All", true, null, Permissions.All.Select(p => PermissionCodes.ToCode(p.Key)).ToHashSet()));
        foreach (var built in BuiltInRoles.All)
            _roles.Add(new(Guid.NewGuid(), built.Name, built.Description, true, null, built.Permissions.Select(PermissionCodes.ToCode).ToHashSet()));
    }

    public Guid RoleId(string name) { EnsureBuiltIns(); return _roles.First(r => r.System && r.Name == name).Id; }

    /// <summary>Switches a person off or on as Tenant Service would, without any rule getting in the way (for setting a scene).</summary>
    public void SetActiveDirect(Guid account, Guid clientId, bool active) =>
        _members.First(m => m.Account == account && m.ClientId == clientId).Active = active;

    public bool IsMember(Guid account, Guid clientId) => _members.Any(m => m.Account == account && m.ClientId == clientId);

    // ---- ITenantAccess -------------------------------------------------------------------------------------------

    public Task<ClientAccessInfo?> ResolveAsync(Guid accountId, Guid clientId, CancellationToken ct = default)
    {
        CheckUp();
        EnsureBuiltIns();
        var member = _members.FirstOrDefault(m => m.Account == accountId && m.ClientId == clientId);
        return Task.FromResult(member is null || !_clients.ContainsKey(clientId) ? null : InfoOf(member));
    }

    public Task<IReadOnlyList<ClientAccessInfo>> ListForAccountAsync(Guid accountId, CancellationToken ct = default)
    {
        CheckUp();
        EnsureBuiltIns();
        return Task.FromResult<IReadOnlyList<ClientAccessInfo>>(
            _members.Where(m => m.Account == accountId && _clients.ContainsKey(m.ClientId)).Select(InfoOf).ToList());
    }

    public Task UpsertClientAsync(Guid agencyId, Guid clientId, string? externalId, string name, bool active, CancellationToken ct = default)
    {
        CheckUp();
        UpsertCalls++;
        _clients[clientId] = (agencyId, name, active);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<TenantMember>> ListMembersAsync(Guid actingAccount, Guid clientId, CancellationToken ct = default)
    {
        Authorize(actingAccount, clientId, Permissions.UsersView, Permissions.UsersManage, Permissions.UsersAssignRoles);
        return Task.FromResult<IReadOnlyList<TenantMember>>(_members.Where(m => m.ClientId == clientId).Select(ToMember).ToList());
    }

    public Task SetMemberRolesAsync(Guid actingAccount, Guid clientId, Guid membershipId, IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default)
    {
        var codes = Authorize(actingAccount, clientId, Permissions.UsersAssignRoles);
        var member = _members.FirstOrDefault(m => m.MembershipId == membershipId && m.ClientId == clientId) ?? throw new PortalException("Member not found.", 404);
        if (roleIds.Count == 0)
            throw new PortalException("At least one role is required.");
        if (member.Account == actingAccount)
            throw new PortalException("Cannot change your own roles.");

        var wanted = roleIds.Distinct().Select(id => _roles.FirstOrDefault(r => r.Id == id && (r.System || r.ClientId == clientId)) ?? throw new PortalException("Invalid role.")).ToList();
        foreach (var role in wanted.Where(r => !member.Roles.Contains(r.Id)))
            if (codes is not null && !role.Codes.IsSubsetOf(codes))
                throw new PortalException($"You can't grant the '{role.Name}' role: it includes permissions you don't have.");

        var admin = RoleId(TenantRoleNames.ClientAdmin);
        if (member.Active && member.Roles.Contains(admin) && !wanted.Any(r => r.Id == admin) && !AnotherActiveAdmin(clientId, member))
            throw new PortalException("A client must keep at least one active Client Admin.");

        member.Roles = wanted.Select(r => r.Id).ToHashSet();
        return Task.CompletedTask;
    }

    public Task SetMemberActiveAsync(Guid actingAccount, Guid clientId, Guid membershipId, bool active, CancellationToken ct = default)
    {
        Authorize(actingAccount, clientId, Permissions.UsersManage);
        var member = _members.FirstOrDefault(m => m.MembershipId == membershipId && m.ClientId == clientId) ?? throw new PortalException("Member not found.", 404);
        if (!active)
        {
            if (member.Account == actingAccount)
                throw new PortalException("Cannot deactivate yourself.");
            if (member.Active && member.Roles.Contains(RoleId(TenantRoleNames.ClientAdmin)) && !AnotherActiveAdmin(clientId, member))
                throw new PortalException("A client must keep at least one active Client Admin.");
        }
        member.Active = active;
        return Task.CompletedTask;
    }

    public Task RemoveMemberAsync(Guid actingAccount, Guid clientId, Guid membershipId, CancellationToken ct = default)
    {
        Authorize(actingAccount, clientId, Permissions.UsersManage);
        _members.RemoveAll(m => m.MembershipId == membershipId && m.ClientId == clientId);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<TenantRole>> ListRolesAsync(Guid actingAccount, Guid clientId, CancellationToken ct = default)
    {
        EnsureBuiltIns();
        Authorize(actingAccount, clientId, Permissions.UsersView, Permissions.UsersAssignRoles, Permissions.RolesManage, Permissions.UsersInvite);
        return Task.FromResult<IReadOnlyList<TenantRole>>(_roles.Where(r => r.System || r.ClientId == clientId).Select(ToRole).ToList());
    }

    public Task<IReadOnlyList<TenantPermission>> ListPermissionsAsync(Guid actingAccount, Guid clientId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<TenantPermission>>(_permissionIds.Select(p => new TenantPermission(p.Value, p.Key)).ToList());

    public Task<TenantRole> SaveRoleAsync(
        Guid actingAccount, Guid clientId, Guid? roleId, string name, string? description, IReadOnlyCollection<Guid> permissionIds, CancellationToken ct = default)
    {
        EnsureBuiltIns();
        var codes = Authorize(actingAccount, clientId, Permissions.RolesManage);
        var wanted = permissionIds.Select(id => _permissionIds.FirstOrDefault(p => p.Value == id).Key ?? throw new PortalException("Invalid permission.")).ToHashSet();
        if (codes is not null && !wanted.IsSubsetOf(codes))
            throw new PortalException("You can't grant a permission you don't hold.");
        if (_roles.Any(r => r.Id != roleId && r.Name == name && (r.System || r.ClientId == clientId)))
            throw new PortalException($"A role named '{name}' already exists.");

        Role role;
        if (roleId is null)
        {
            role = new Role(Guid.NewGuid(), name, description ?? string.Empty, false, clientId, wanted);
            _roles.Add(role);
        }
        else
        {
            var existing = _roles.FirstOrDefault(r => r.Id == roleId && r.ClientId == clientId) ?? throw new PortalException("Role not found.", 404);
            role = existing with { Name = name, Description = description ?? string.Empty, Codes = wanted };
            _roles[_roles.IndexOf(existing)] = role;
        }
        return Task.FromResult(ToRole(role));
    }

    public Task DeleteRoleAsync(Guid actingAccount, Guid clientId, Guid roleId, CancellationToken ct = default)
    {
        Authorize(actingAccount, clientId, Permissions.RolesManage);
        var role = _roles.FirstOrDefault(r => r.Id == roleId && r.ClientId == clientId) ?? throw new PortalException("Role not found.", 404);
        if (_members.Any(m => m.Roles.Contains(roleId)))
            throw new PortalException("Cannot delete a role that is still assigned to one or more users.");
        _roles.Remove(role);
        return Task.CompletedTask;
    }

    public Task<AccessImportReport> ImportClientAsync(
        Guid clientId, IReadOnlyList<LegacyRole> customRoles, IReadOnlyList<LegacyMember> members, CancellationToken ct = default)
    {
        CheckUp();
        EnsureBuiltIns();
        ImportCalls++;
        if (!_clients.ContainsKey(clientId))
            throw new PortalException("Client not found.", 404);

        var warnings = new List<string>();
        var created = 0;
        var existing = 0;
        foreach (var role in customRoles)
        {
            if (_roles.Any(r => r.Name == role.Name && (r.System || r.ClientId == clientId)))
            {
                existing++;
                continue;
            }
            _roles.Add(new Role(Guid.NewGuid(), role.Name, role.Description ?? string.Empty, false, clientId, role.PermissionCodes.Where(_permissionIds.ContainsKey).ToHashSet()));
            created++;
        }

        var granted = 0;
        foreach (var m in members)
        {
            var ids = m.RoleNames.Select(n => _roles.FirstOrDefault(r => r.Name == n && (r.System || r.ClientId == clientId))?.Id).Where(id => id is not null).Select(id => id!.Value).ToHashSet();
            if (ids.Count == 0)
            {
                warnings.Add($"{m.Email} has no role to be given, so was not brought over.");
                continue;
            }
            var member = _members.FirstOrDefault(x => x.Account == m.AccountId && x.ClientId == clientId);
            if (member is null)
                _members.Add(member = new Member { Account = m.AccountId, ClientId = clientId, Email = m.Email ?? string.Empty, Name = m.FullName ?? string.Empty });
            member.Roles.UnionWith(ids);
            member.Active = m.Active;
            granted++;
        }
        return Task.FromResult(new AccessImportReport(created, existing, granted, warnings));
    }

    /// <summary>How many times the one-time import was called.</summary>
    public int ImportCalls { get; private set; }

    // ---- IInvitations --------------------------------------------------------------------------------------------

    public Task<InviteInfo> InviteAsync(Guid invitingAccount, Guid clientId, string email, string? fullName, IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default)
    {
        EnsureBuiltIns();
        var codes = Authorize(invitingAccount, clientId, Permissions.UsersInvite);
        if (roleIds.Count == 0)
            throw new PortalException("At least one role is required.");
        foreach (var id in roleIds)
        {
            var role = _roles.FirstOrDefault(r => r.Id == id && (r.System || r.ClientId == clientId)) ?? throw new PortalException("Invalid role.");
            if (codes is not null && !role.Codes.IsSubsetOf(codes))
                throw new PortalException($"You can't grant the '{role.Name}' role: it includes permissions you don't have.");
        }
        email = email.Trim().ToLowerInvariant();
        if (_members.Any(m => m.ClientId == clientId && m.Email == email && m.Active))
            throw new PortalException("This person already belongs to this client.");

        foreach (var prior in _invites.Where(i => i.ClientId == clientId && i.Email == email && !i.Accepted))
            prior.Expires = DateTime.UtcNow;
        var invite = new Invite { ClientId = clientId, Email = email, Name = fullName, RoleIds = roleIds.Distinct().ToList() };
        Send(invite);
        _invites.Add(invite);
        return Task.FromResult(ToInvite(invite));
    }

    public Task<IReadOnlyList<InviteInfo>> ListPendingAsync(Guid clientId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<InviteInfo>>(_invites.Where(i => i.ClientId == clientId && !i.Accepted && i.Expires > DateTime.UtcNow).Select(ToInvite).ToList());

    public Task<InviteInfo> ResendAsync(Guid invitationId, Guid actingAccount, CancellationToken ct = default)
    {
        var invite = _invites.FirstOrDefault(i => i.Id == invitationId && !i.Accepted) ?? throw new PortalException("Invitation not found.");
        Authorize(actingAccount, invite.ClientId, Permissions.UsersInvite);
        Send(invite);
        return Task.FromResult(ToInvite(invite));
    }

    public Task RevokeAsync(Guid invitationId, Guid actingAccount, CancellationToken ct = default)
    {
        var invite = _invites.FirstOrDefault(i => i.Id == invitationId && !i.Accepted) ?? throw new PortalException("Invitation not found.");
        Authorize(actingAccount, invite.ClientId, Permissions.UsersInvite);
        invite.Expires = DateTime.UtcNow;
        return Task.CompletedTask;
    }

    public Task<InvitePreview?> PreviewAsync(string token, CancellationToken ct = default)
    {
        var invite = _invites.FirstOrDefault(i => i.Token == token);
        if (invite is null)
            return Task.FromResult<InvitePreview?>(null);
        _clients.TryGetValue(invite.ClientId, out var client);
        return Task.FromResult<InvitePreview?>(new InvitePreview(invite.Email, invite.Name, client.Name ?? string.Empty, "Agency",
            !invite.Accepted && invite.Expires > DateTime.UtcNow, identity.AccountOf(invite.Email) is not null, invite.Expires));
    }

    public Task<AcceptedInvite> AcceptAsync(string token, string? fullName, string? password, CancellationToken ct = default)
    {
        var invite = _invites.FirstOrDefault(i => i.Token == token) ?? throw new PortalException("This invitation link is invalid.");
        if (invite.Accepted)
            throw new PortalException("This invitation has already been used.");
        if (invite.Expires <= DateTime.UtcNow)
            throw new PortalException("This invitation has expired.");

        var account = identity.AccountOf(invite.Email);
        var created = account is null;
        if (created)
        {
            if (string.IsNullOrEmpty(password))
                throw new PortalException("A password is required.");
            account = identity.AddAccount(invite.Email, password);
        }

        EnsureBuiltIns();
        _members.RemoveAll(m => m.Account == account && m.ClientId == invite.ClientId);
        _members.Add(new Member
        {
            Account = account!.Value, ClientId = invite.ClientId, Email = invite.Email,
            Name = string.IsNullOrWhiteSpace(fullName) ? invite.Name ?? invite.Email : fullName, Roles = invite.RoleIds.ToHashSet(),
        });
        invite.Accepted = true;
        return Task.FromResult(new AcceptedInvite(account.Value, invite.ClientId, created));
    }

    // ---- internals -----------------------------------------------------------------------------------------------

    private void Send(Invite invite)
    {
        invite.Token = $"tok{++_tokens:x8}";
        invite.Expires = DateTime.UtcNow.AddDays(7);
        InvitationsSent++;
    }

    private bool AnotherActiveAdmin(Guid clientId, Member except) =>
        _members.Any(m => m.ClientId == clientId && m != except && m.Active && m.Roles.Contains(RoleId(TenantRoleNames.ClientAdmin)));

    /// <summary>Refuses unless the account is agency staff or holds one of the permissions in the client. Returns what they hold, or null for agency staff (unrestricted).</summary>
    private HashSet<string>? Authorize(Guid account, Guid clientId, params string[] anyOfKeys)
    {
        if (AgencyAccounts.Contains(account))
            return null;
        var member = _members.FirstOrDefault(m => m.Account == account && m.ClientId == clientId && m.Active);
        if (member is null)
            throw new PortalException("Forbidden.", 403);
        var held = member.Roles.SelectMany(id => _roles.First(r => r.Id == id).Codes).ToHashSet();
        if (!anyOfKeys.Any(k => held.Contains(PermissionCodes.ToCode(k))))
            throw new PortalException("Forbidden.", 403);
        return held;
    }

    private ClientAccessInfo InfoOf(Member m)
    {
        var client = _clients[m.ClientId];
        var roles = m.Roles.Select(id => _roles.First(r => r.Id == id)).ToList();
        var active = m.Active && client.Active;
        return new ClientAccessInfo(m.ClientId, client.Name, client.Agency, active ? "Active" : "Inactive",
            roles.Select(r => r.Name).Order().ToList(), active ? roles.SelectMany(r => r.Codes).Distinct().Order().ToList() : []);
    }

    private TenantMember ToMember(Member m) => new(m.MembershipId, m.Account, m.Name, m.Email, m.Active ? "Active" : "Inactive",
        m.Roles.Select(id => new TenantRoleRef(id, _roles.First(r => r.Id == id).Name)).ToList());

    private TenantRole ToRole(Role r) => new(r.Id, r.Name, r.Description, r.System,
        r.Codes.Select(c => new TenantPermission(_permissionIds[c], c)).ToList());

    private static InviteInfo ToInvite(Invite i) => new(i.Id, i.ClientId, i.Email, i.Name, i.RoleIds, i.Expires, i.SentAt);
}
