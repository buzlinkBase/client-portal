using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClientPortal.Core.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClientPortal.Infrastructure;

/// <summary>Where Tenant Service is and how the portal proves itself to it (configuration section <c>TenantService</c>).</summary>
public class TenantServiceSettings
{
    public const string Section = "TenantService";

    /// <summary>Base address of Tenant Service. Falls back to <c>AgencyAuth:TenantServiceUrl</c>.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>The shared key presented as <c>X-Api-Key</c> on every call (Tenant Service's <c>ApiKeySettings:ApiKey</c>); without it nothing is sent.</summary>
    public string ApiKey { get; set; } = string.Empty;
}

/// <summary>
/// The portal's client for Tenant Service's internal client-access endpoints (<c>api/v1/internal/...</c>), which hold who belongs to each
/// client and what their roles allow. Management calls name the person acting in <c>X-Acting-User-Id</c>; Tenant Service decides from what
/// that person holds in the client whether they may. A refusal comes back with its reason and status.
/// </summary>
public sealed class TenantServiceClient(HttpClient http, IOptions<TenantServiceSettings> options, ILogger<TenantServiceClient> logger) : ITenantAccess
{
    private const string Access = "api/v1/internal/client-access";
    private const string Clients = "api/v1/internal/clients";
    private const string ActingUser = "X-Acting-User-Id";
    private const string Unavailable = "Users and roles are temporarily unavailable. Please try again shortly.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // A 404 here is an answer ("no such client / no standing / no such member"), not a fault.
    private static readonly IReadOnlySet<HttpStatusCode> Refusals = new HashSet<HttpStatusCode>(ServiceCall.Refusals) { HttpStatusCode.NotFound };

    public async Task<ClientAccessInfo?> ResolveAsync(Guid accountId, Guid clientId, CancellationToken ct = default)
    {
        try
        {
            return ToAccess(await SendAsync(HttpMethod.Get, $"{Access}/accounts/{accountId}/clients/{clientId}", null, null, ct));
        }
        catch (PortalException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<ClientAccessInfo>> ListForAccountAsync(Guid accountId, CancellationToken ct = default) =>
        Items(await SendAsync(HttpMethod.Get, $"{Access}/accounts/{accountId}/clients", null, null, ct)).Select(ToAccess).ToList();

    public async Task UpsertClientAsync(Guid agencyId, Guid clientId, string? externalId, string name, bool active, CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Put, $"{Access}/clients/{clientId}", new { tenantId = agencyId, externalId, name, active }, null, ct);

    public async Task<IReadOnlyList<TenantMember>> ListMembersAsync(Guid actingAccount, Guid clientId, CancellationToken ct = default) =>
        Items(await SendAsync(HttpMethod.Get, $"{Clients}/{clientId}/members", null, actingAccount, ct)).Select(ToMember).ToList();

    public async Task SetMemberRolesAsync(Guid actingAccount, Guid clientId, Guid membershipId, IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Put, $"{Clients}/{clientId}/members/{membershipId}/roles", new { roleIds }, actingAccount, ct);

    public async Task SetMemberActiveAsync(Guid actingAccount, Guid clientId, Guid membershipId, bool active, CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Patch, $"{Clients}/{clientId}/members/{membershipId}/status", new { status = active ? "Active" : "Inactive" }, actingAccount, ct);

    public async Task RemoveMemberAsync(Guid actingAccount, Guid clientId, Guid membershipId, CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Delete, $"{Clients}/{clientId}/members/{membershipId}", null, actingAccount, ct);

    public async Task<IReadOnlyList<TenantRole>> ListRolesAsync(Guid actingAccount, Guid clientId, CancellationToken ct = default) =>
        Items(await SendAsync(HttpMethod.Get, $"{Clients}/{clientId}/roles", null, actingAccount, ct)).Select(ToRole).ToList();

    public async Task<IReadOnlyList<TenantPermission>> ListPermissionsAsync(Guid actingAccount, Guid clientId, CancellationToken ct = default) =>
        Items(await SendAsync(HttpMethod.Get, $"{Clients}/{clientId}/roles/permissions", null, actingAccount, ct)).Select(ToPermission).ToList();

    public async Task<TenantRole> SaveRoleAsync(
        Guid actingAccount, Guid clientId, Guid? roleId, string name, string? description, IReadOnlyCollection<Guid> permissionIds, CancellationToken ct = default)
    {
        var body = new { name, description = description ?? string.Empty, permissionIds };
        var id = roleId;
        if (id is null)
            id = (await SendAsync(HttpMethod.Post, $"{Clients}/{clientId}/roles", body, actingAccount, ct)).GetProperty("id").GetGuid();
        else
            await SendAsync(HttpMethod.Put, $"{Clients}/{clientId}/roles/{id}", body, actingAccount, ct);

        // The write answers with little; the role as it now stands is what callers want.
        return (await ListRolesAsync(actingAccount, clientId, ct)).FirstOrDefault(r => r.Id == id)
               ?? throw new PortalException("Role not found.", 404);
    }

    public async Task DeleteRoleAsync(Guid actingAccount, Guid clientId, Guid roleId, CancellationToken ct = default) =>
        await SendAsync(HttpMethod.Delete, $"{Clients}/{clientId}/roles/{roleId}", null, actingAccount, ct);

    public async Task<AccessImportReport> ImportClientAsync(
        Guid clientId, IReadOnlyList<LegacyRole> customRoles, IReadOnlyList<LegacyMember> members, CancellationToken ct = default)
    {
        var data = await SendAsync(HttpMethod.Put, $"{Access}/clients/{clientId}/import", new { customRoles, members }, null, ct);
        return new AccessImportReport(
            data.GetProperty("rolesCreated").GetInt32(),
            data.GetProperty("rolesAlreadyThere").GetInt32(),
            data.GetProperty("membersGranted").GetInt32(),
            Strings(data, "warnings"));
    }

    // ---- wire ----------------------------------------------------------------------------------------------------

    private static IEnumerable<JsonElement> Items(JsonElement data) =>
        data.ValueKind == JsonValueKind.Array ? data.EnumerateArray() : [];

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static List<string> Strings(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToList() : [];

    private static ClientAccessInfo ToAccess(JsonElement e) => new(
        e.GetProperty("clientEntityId").GetGuid(),
        Str(e, "clientName") ?? string.Empty,
        e.GetProperty("tenantId").GetGuid(),
        Str(e, "status") ?? string.Empty,
        Strings(e, "roles"),
        Strings(e, "permissions"));

    private static TenantMember ToMember(JsonElement e) => new(
        e.GetProperty("membershipId").GetGuid(),
        e.GetProperty("userId").GetGuid(),
        Str(e, "fullName"),
        Str(e, "email"),
        Str(e, "status") ?? string.Empty,
        e.GetProperty("roles").EnumerateArray().Select(r => new TenantRoleRef(r.GetProperty("id").GetGuid(), Str(r, "name") ?? string.Empty)).ToList());

    private static TenantPermission ToPermission(JsonElement e) => new(e.GetProperty("id").GetGuid(), Str(e, "code") ?? string.Empty);

    private static TenantRole ToRole(JsonElement e) => new(
        e.GetProperty("id").GetGuid(),
        Str(e, "name") ?? string.Empty,
        Str(e, "description") ?? string.Empty,
        e.GetProperty("isSystemRole").GetBoolean(),
        e.GetProperty("permissions").EnumerateArray().Select(ToPermission).ToList());

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body, Guid? actingAccount, CancellationToken ct)
    {
        // Tenant Service answers the portal's server only, which proves itself with the shared key on every call.
        if (string.IsNullOrWhiteSpace(options.Value.ApiKey))
            throw new PortalException(Unavailable, 503);
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: Json);
        request.Headers.Add("X-Api-Key", options.Value.ApiKey);
        if (actingAccount is { } acting)
            request.Headers.Add(ActingUser, acting.ToString());
        return await ServiceCall.SendAsync(http, request, logger, $"Tenant Service {method} {path}", Unavailable, Refusals, ct);
    }
}
