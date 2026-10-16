using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services;

public interface IClientAuthService
{
    Task<AuthResult> LoginAsync(LoginRequest request, string? ip, CancellationToken ct = default);
    Task<InvitePreviewDto?> PreviewInviteAsync(string? token, CancellationToken ct = default);
    Task<AuthResult> AcceptInviteAsync(AcceptInviteRequest request, string? ip, CancellationToken ct = default);
    Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default);
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default);
    Task<AuthResult> RefreshAsync(RefreshRequest request, CancellationToken ct = default);
    Task LogoutAsync(RefreshRequest request, CancellationToken ct = default);
}

/// <summary>
/// Sign-in for client users. Who they are and whether the password is right is AuthApi's job (<see cref="IIdentityProvider"/>); which clients
/// they belong to, and what they may do in each, is Tenant Service's (<see cref="IClientAccessResolver"/>). This service puts the two together:
/// a correct password only opens the portal for someone who belongs to at least one active client.
/// </summary>
public sealed class ClientAuthService(
    IPortalDb db,
    IIdentityProvider identity,
    IInvitations invitations,
    IClientAccessResolver access,
    IActivityRecorder activity,
    IOptions<PortalSettings> options,
    TimeProvider clock) : IClientAuthService
{
    private readonly PortalSettings _s = options.Value;
    private const string NoAccess = "This account does not have access to the client portal.";
    private const string Disabled = "This account is disabled.";
    private const string InvalidLink = "This link is invalid or has expired.";

    public async Task<AuthResult> LoginAsync(LoginRequest request, string? ip, CancellationToken ct = default)
    {
        var session = await identity.LoginAsync(Normalize(request.Email), request.Password ?? string.Empty, ct);

        // The password was right, but that does not make them one of ours: someone with an HRIS login is not a portal user.
        return await StartSessionAsync(session, request.ClientId, noAccessStatus: 403, "auth.login", ip, ct, request.PreferredClientId);
    }

    /// <summary>What the accept page shows. Null for a link that doesn't exist.</summary>
    public async Task<InvitePreviewDto?> PreviewInviteAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;
        var preview = await invitations.PreviewAsync(token, ct);
        return preview is null ? null : new InvitePreviewDto(preview.Email, preview.Name, preview.ClientName, preview.CompanyName, preview.Valid, preview.AccountExists);
    }

    public async Task<AuthResult> AcceptInviteAsync(AcceptInviteRequest request, string? ip, CancellationToken ct = default)
    {
        var preview = await invitations.PreviewAsync(request.Token ?? string.Empty, ct);
        if (preview is not { Valid: true })
            throw new PortalException(InvalidLink, 400);
        if (!string.IsNullOrEmpty(request.Password))
            ValidatePassword(request.Password);

        // Auth Service makes the login (or finds theirs) and has Tenant Service give them the invited roles.
        var accepted = await invitations.AcceptAsync(request.Token!, request.FullName, request.Password, ct);

        // Their row in the portal is claimed now (it carries the sites they were given), not on some later request.
        await access.ResolveAsync(accepted.AccountId, accepted.ClientId, preview.Email, request.FullName ?? preview.Name, ct);

        if (!accepted.AccountCreated)
            throw new PortalException("An account already exists for this email address, and your access has been added. Sign in with its password to open the client portal.", 409);

        var session = await identity.LoginAsync(Normalize(preview.Email), request.Password ?? string.Empty, ct);
        return await StartSessionAsync(session, accepted.ClientId, noAccessStatus: 403, "auth.password-set", ip, ct);
    }

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default)
    {
        // Always succeeds from the caller's point of view: the identity service never says whether an address has an account.
        var email = Normalize(request.Email);
        if (email.Length > 0)
            await identity.ForgotPasswordAsync(email, ct);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        ValidatePassword(request.NewPassword);
        await identity.ResetPasswordAsync(Normalize(request.Email), request.Token ?? string.Empty, request.NewPassword, ct);
    }

    public async Task<AuthResult> RefreshAsync(RefreshRequest request, CancellationToken ct = default)
    {
        var session = await identity.RefreshAsync(request.RefreshToken ?? string.Empty, ct);
        // A session can only be refreshed by someone who still belongs to a client. If the one they were working in is no longer open to them
        // (it was switched off, or they were removed) but another is, they carry on in that one; only with nowhere left to go is the session ended.
        return await StartSessionAsync(session, request.ClientId, noAccessStatus: 401, null, null, ct, fallbackToFirst: true);
    }

    public async Task LogoutAsync(RefreshRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            return;
        await identity.LogoutAsync(request.RefreshToken, ct);
    }

    private static string Normalize(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>Ends the identity session that was just opened and builds the refusal, so a person the portal turns away holds no live session.</summary>
    private async Task<PortalException> DenyAsync(IdentitySession session, string message, int status, string? code = null)
    {
        try
        {
            await identity.LogoutAsync(session.RefreshToken);
        }
        catch (PortalException)
        {
            // The session ends on its own; the refusal is what matters.
        }
        return new PortalException(message, status, code);
    }

    private async Task<AuthResult> StartSessionAsync(
        IdentitySession session, Guid? requestedClient, int noAccessStatus, string? auditAction, string? ip, CancellationToken ct,
        Guid? preferredClient = null, bool fallbackToFirst = false)
    {
        IReadOnlyList<ClientAccessInfo> clients;
        try
        {
            clients = await access.ListClientsAsync(session.AccountId, ct);
        }
        catch (PortalException ex) when (ex.Code is not null)
        {
            // The agency is suspended: the person is who they say, but the portal is closed to them for now. Say why.
            throw await DenyAsync(session, ex.Message, ex.Status, ex.Code);
        }
        if (clients.Count == 0)
            throw await DenyAsync(session, noAccessStatus == 401 ? "Session expired." : NoAccess, noAccessStatus);

        // An explicit request is honoured or refused; a preference (or a refresh whose client closed) only ever steers, never blocks.
        var target = requestedClient is { } wanted
            ? clients.FirstOrDefault(c => c.ClientId == wanted) ?? (fallbackToFirst ? clients[0] : null)
            : clients.FirstOrDefault(c => c.ClientId == preferredClient) ?? clients[0];
        if (target is null)
            throw await DenyAsync(session, noAccessStatus == 401 ? "Session expired." : Disabled, noAccessStatus);

        ResolvedAccess? resolved;
        try
        {
            resolved = await access.ResolveAsync(session.AccountId, target.ClientId, session.Email, null, ct);
        }
        catch (PortalException ex) when (ex.Code is not null)
        {
            throw await DenyAsync(session, ex.Message, ex.Status, ex.Code);
        }
        if (resolved is null)
            throw await DenyAsync(session, noAccessStatus == 401 ? "Session expired." : Disabled, noAccessStatus);

        if (auditAction is not null)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            resolved.User.LastLoginAt = now;
            activity.Record(resolved.User.AgencyId, resolved.User.ClientId, resolved.User.Id, auditAction, "user", resolved.User.Email, ip);
            await db.SaveChangesAsync(ct);
        }

        var user = new SessionUser(resolved.User.Id, resolved.Client.Id, resolved.User.Email, resolved.User.FullName,
            resolved.IsClientAdmin, resolved.Permissions.OrderBy(p => p).ToList());
        return new AuthResult(session.AccessToken, session.RefreshToken, session.AccessTokenExpiresAt, session.RefreshTokenExpiresAt, user,
            clients.Select(c => new ClientChoice(c.ClientId, c.ClientName)).ToList());
    }

    private void ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < _s.MinPasswordLength
            || !password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            throw new PortalException($"Password must be at least {_s.MinPasswordLength} characters and contain a letter and a digit.");
    }
}
