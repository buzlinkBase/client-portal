using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Models;
using ClientPortal.Core.Security;
using ClientPortal.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClientPortal.Core.Services;

public interface IClientAuthService
{
    Task<AuthResult> LoginAsync(LoginRequest request, string? ip, CancellationToken ct = default);
    Task<AuthResult> AcceptInviteAsync(AcceptInviteRequest request, string? ip, CancellationToken ct = default);
    Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default);
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default);
    Task<AuthResult> RefreshAsync(RefreshRequest request, CancellationToken ct = default);
    Task LogoutAsync(RefreshRequest request, CancellationToken ct = default);
}

/// <summary>
/// Sign-in for client users. Who they are and whether the password is right is AuthApi's job (<see cref="IIdentityProvider"/>);
/// this service answers the portal's own question: is that person one of this portal's users, and what may they do.
/// </summary>
public sealed class ClientAuthService(
    IPortalDb db,
    IIdentityProvider identity,
    IPermissionResolver resolver,
    IInviteIssuer invites,
    IActivityRecorder activity,
    IOptions<PortalSettings> options,
    TimeProvider clock) : IClientAuthService
{
    private readonly PortalSettings _s = options.Value;
    private const string NoAccess = "This account does not have access to the client portal.";
    private const string Disabled = "This account is disabled.";

    public async Task<AuthResult> LoginAsync(LoginRequest request, string? ip, CancellationToken ct = default)
    {
        var session = await identity.LoginAsync(Normalize(request.Email), request.Password ?? string.Empty, ct);
        var now = clock.GetUtcNow().UtcDateTime;

        // The password was right, but that does not make them one of ours: someone with an HRIS login is not a portal user.
        var user = await ResolveUserAsync(session, now, link: true, ct);
        if (user is null)
            throw await DenyAsync(session, NoAccess, 403);
        if (!await CanSignInAsync(user, ct))
            throw await DenyAsync(session, Disabled, 403);

        user.LastLoginAt = now;
        activity.Record(user.AgencyId, user.ClientId, user.Id, "auth.login", "user", user.Email, ip);
        return await StartSessionAsync(user, session, ct);
    }

    public async Task<AuthResult> AcceptInviteAsync(AcceptInviteRequest request, string? ip, CancellationToken ct = default)
    {
        ValidatePassword(request.Password);
        var now = clock.GetUtcNow().UtcDateTime;
        var hash = TokenHasher.Hash(request.Token ?? string.Empty);
        var invite = await db.Invites.FirstOrDefaultAsync(i => i.TokenHash == hash, ct);
        if (invite is null || invite.AcceptedAt is not null || invite.RevokedAt is not null || invite.ExpiresAt < now)
            throw new PortalException("This link is invalid or has expired.", 400);

        var user = await db.Users.FirstAsync(u => u.Id == invite.UserId, ct);
        if (!await CanSignInAsync(user, ct))
            throw new PortalException(Disabled, 403);
        if (user.AuthUserId is not null)
            throw new PortalException("This link is invalid or has expired.", 400);

        // The login is created first: if saving the portal side then fails, signing in with the chosen password links the two.
        var account = await identity.EnsureAccountAsync(user.Email, user.FullName, request.Password, ct);
        if (!account.Created)
            throw new PortalException("An account already exists for this email address. Sign in with its password to open the client portal.", 409);

        invite.AcceptedAt = now;
        user.AuthUserId = account.AccountId;
        user.LastLoginAt = now;
        activity.Record(user.AgencyId, user.ClientId, user.Id, "auth.password-set", "user", user.Email, ip);
        var session = await identity.LoginAsync(user.Email, request.Password, ct);
        return await StartSessionAsync(user, session, ct);
    }

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default)
    {
        var email = Normalize(request.Email);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email && u.IsActive, ct);
        // Always succeeds from the caller's point of view.
        if (user is null || !await CanSignInAsync(user, ct))
            return;

        if (user.AuthUserId is null)
            await invites.IssueAsync(user, null, isReset: false, ct);
        else
            await identity.ForgotPasswordAsync(user.Email, ct);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        ValidatePassword(request.NewPassword);
        await identity.ResetPasswordAsync(Normalize(request.Email), request.Token ?? string.Empty, request.NewPassword, ct);
    }

    public async Task<AuthResult> RefreshAsync(RefreshRequest request, CancellationToken ct = default)
    {
        var session = await identity.RefreshAsync(request.RefreshToken ?? string.Empty, ct);
        var now = clock.GetUtcNow().UtcDateTime;

        // No linking here: a session can only be refreshed by someone who already signed in as a portal user.
        var user = await ResolveUserAsync(session, now, link: false, ct);
        if (user is null || !await CanSignInAsync(user, ct))
            throw await DenyAsync(session, "Session expired.", 401);

        return await StartSessionAsync(user, session, ct);
    }

    public async Task LogoutAsync(RefreshRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            return;
        await identity.LogoutAsync(request.RefreshToken, ct);
    }

    private static string Normalize(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>
    /// The portal user behind an AuthApi login. A login that is not linked yet is linked by email when an invitation is waiting for
    /// it: the person proved who they are by signing in, so an invited person who already had an account simply uses it.
    /// </summary>
    private async Task<ClientUser?> ResolveUserAsync(IdentitySession session, DateTime now, bool link, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.AuthUserId == session.AccountId, ct);
        if (user is not null || !link)
            return user;

        var email = Normalize(session.Email);
        user = await db.Users.FirstOrDefaultAsync(u => u.Email == email && u.AuthUserId == null, ct);
        if (user is null)
            return null;

        user.AuthUserId = session.AccountId;
        foreach (var invite in await db.Invites.Where(i => i.UserId == user.Id && i.AcceptedAt == null && i.RevokedAt == null).ToListAsync(ct))
            invite.AcceptedAt = now;
        activity.Record(user.AgencyId, user.ClientId, user.Id, "auth.linked", "user", user.Email);
        return user;
    }

    private async Task<bool> CanSignInAsync(ClientUser user, CancellationToken ct) =>
        user.IsActive && await db.Clients.AnyAsync(c => c.Id == user.ClientId && c.IsActive, ct);

    /// <summary>Ends the identity session that was just opened and builds the refusal, so a person the portal turns away holds no live session.</summary>
    private async Task<PortalException> DenyAsync(IdentitySession session, string message, int status)
    {
        try
        {
            await identity.LogoutAsync(session.RefreshToken);
        }
        catch (PortalException)
        {
            // The session ends on its own; the refusal is what matters.
        }
        return new PortalException(message, status);
    }

    private async Task<AuthResult> StartSessionAsync(ClientUser user, IdentitySession session, CancellationToken ct)
    {
        var permissions = await resolver.EffectiveAsync(user, ct);
        await db.SaveChangesAsync(ct);
        return new AuthResult(session.AccessToken, session.RefreshToken, session.AccessTokenExpiresAt, session.RefreshTokenExpiresAt,
            new SessionUser(user.Id, user.ClientId, user.Email, user.FullName, user.IsClientAdmin, permissions.OrderBy(p => p).ToList()));
    }

    private void ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < _s.MinPasswordLength
            || !password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            throw new PortalException($"Password must be at least {_s.MinPasswordLength} characters and contain a letter and a digit.");
    }
}
