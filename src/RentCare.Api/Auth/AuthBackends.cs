using RentCare.Api.Supabase;
using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;
using RentCare.Infrastructure.Demo;
using RentCare.Infrastructure.Server.Supabase;

namespace RentCare.Api.Auth;

/// <summary>Sign-in operations behind /api/auth. Demo mode uses in-memory accounts, Supabase mode uses Supabase Auth.</summary>
public interface IAuthBackend
{
    Task<AuthSession> LoginAsync(LoginRequest request, CancellationToken ct);
    Task<AuthSession> RegisterAsync(RegisterRequest request, CancellationToken ct);
    Task<AuthSession> RefreshAsync(string refreshToken, CancellationToken ct);
    Task ForgotPasswordAsync(string email, CancellationToken ct);
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct);
    Task LogoutAsync(string? accessToken, CancellationToken ct);
}

public sealed class DemoAuthBackend(DemoDataStore store, DemoTokenService tokens) : IAuthBackend
{
    public Task<AuthSession> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        lock (store.Sync)
        {
            var user = store.ValidateCredentials(request.Email, request.Password)
                       ?? throw new RentCareException("The email or password is incorrect.", "invalid_credentials", 401);
            return Task.FromResult(tokens.Issue(new UserDto(user.Id, user.Email, user.FullName, user.Phone, user.Role)));
        }
    }

    public async Task<AuthSession> RegisterAsync(RegisterRequest request, CancellationToken ct) =>
        tokens.Issue((await new DemoAuthService(store, new DemoOptions { LatencyMs = 0 }).RegisterAsync(request, ct)).User);

    public Task<AuthSession> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        var id = tokens.Redeem(refreshToken) ?? throw new UnauthenticatedException("Session expired. Please sign in again.");
        lock (store.Sync)
        {
            var u = store.UserById(id);
            return Task.FromResult(tokens.Issue(new UserDto(u.Id, u.Email, u.FullName, u.Phone, u.Role)));
        }
    }

    public Task ForgotPasswordAsync(string email, CancellationToken ct) => Task.CompletedTask;
    public Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct) =>
        throw new RentCareException("Password reset is not available in demo mode.", "demo_mode", 409);
    public Task LogoutAsync(string? accessToken, CancellationToken ct) => Task.CompletedTask;
}

public sealed class SupabaseAuthBackend(SupabaseAuthClient auth, SupabaseDataSession session, IHttpContextAccessor http, IConfiguration config) : IAuthBackend
{
    public async Task<AuthSession> LoginAsync(LoginRequest request, CancellationToken ct) =>
        await ToSessionAsync(await auth.SignInAsync(request.Email.Trim(), request.Password, ct), ct);

    public async Task<AuthSession> RefreshAsync(string refreshToken, CancellationToken ct) =>
        await ToSessionAsync(await auth.RefreshAsync(refreshToken, ct), ct);

    public async Task<AuthSession> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        await session.OpenWriteAsync(ct);
        var code = request.InviteCode.Trim();
        if (!session.Store.InviteCodes.TryGetValue(code, out var invite)
            || invite.UnitId is { } unit && session.Store.ActiveTenancyForUnit(unit) is not null)
            throw new ValidationFailedException(new Dictionary<string, string[]> { [nameof(request.InviteCode)] = ["This invitation code is not valid or has already been used."] });

        await new DemoAuthService(session.Store, new DemoOptions { LatencyMs = 0 }).RegisterAsync(request, ct);
        await session.UseInviteAsync(code, ct);
        await SupabaseSetup.CommitAndPublishAsync(session, http.HttpContext!);
        return await LoginAsync(new LoginRequest { Email = request.Email, Password = request.Password }, ct);
    }

    public Task ForgotPasswordAsync(string email, CancellationToken ct)
    {
        // Never build the link from the Host header: it is controlled by the caller
        var site = config["App:PublicUrl"] ?? config["RENDER_EXTERNAL_URL"]
                   ?? throw new RentCareException("Password reset is not configured (App__PublicUrl).", "not_configured", 503);
        return auth.SendRecoveryAsync(email.Trim(), $"{site.TrimEnd('/')}/reset-password", ct);
    }

    public Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct) => auth.UpdatePasswordAsync(request.AccessToken, request.Password, ct);

    public Task LogoutAsync(string? accessToken, CancellationToken ct) =>
        accessToken is null ? Task.CompletedTask : auth.SignOutAsync(accessToken, ct);

    private async Task<AuthSession> ToSessionAsync(SupabaseAuthClient.TokenResponse token, CancellationToken ct)
    {
        await session.OpenReadAsync(ct);
        var user = session.Store.Users.FirstOrDefault(u => u.Id == token.User.Id);
        if (user is not { IsActive: true }) throw new ForbiddenException("This account is not active. Contact your property manager.");
        return new AuthSession(new UserDto(user.Id, user.Email, user.FullName, user.Phone, user.Role, user.AvatarUrl),
            token.AccessToken, token.RefreshToken, DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn), IsDemo: false);
    }
}
