using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;
using RentCare.Infrastructure.Demo;
using RentCare.Infrastructure.Server.Background;

namespace RentCare.Api.Auth;

public static class RentCareClaims
{
    public const string Role = "role";
    public const string Name = "name";
    public const string Email = "email";
    public const string Subject = "sub";
    public const string StaffPolicy = "Staff";
    public const string WorkerPolicy = "Worker";
    public const string TenantPolicy = "Tenant";
}

/// <summary>
/// Issues short-lived JWTs for DEMO MODE ONLY. In production Supabase Auth issues the tokens and this class is not used:
/// the API validates Supabase JWTs with the project signing keys instead (see SupabaseSetup).
/// </summary>
public sealed class DemoTokenService
{
    public const string Issuer = "rentcare-demo";
    public const string Audience = "rentcare-clients";
    private readonly ConcurrentDictionary<string, Guid> _refreshTokens = new();

    public DemoTokenService(IConfiguration config)
    {
        var configured = config["Jwt:DevSigningKey"];
        // A random key per process when not configured: tokens become invalid on restart, which matches the in-memory demo data.
        KeyBytes = string.IsNullOrWhiteSpace(configured) ? RandomNumberGenerator.GetBytes(48) : Encoding.UTF8.GetBytes(configured);
    }

    public byte[] KeyBytes { get; }
    public SymmetricSecurityKey SigningKey => new(KeyBytes);

    public AuthSession Issue(UserDto user)
    {
        var expires = DateTimeOffset.UtcNow.AddHours(2);
        var token = new JwtSecurityToken(Issuer, Audience,
        [
            new Claim(RentCareClaims.Subject, user.Id.ToString()),
            new Claim(RentCareClaims.Email, user.Email),
            new Claim(RentCareClaims.Name, user.FullName),
            new Claim(RentCareClaims.Role, user.Role.ToString()),
        ], expires: expires.UtcDateTime, signingCredentials: new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256));
        var refresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        _refreshTokens[refresh] = user.Id;
        return new AuthSession(user, new JwtSecurityTokenHandler().WriteToken(token), refresh, expires, IsDemo: true);
    }

    public Guid? Redeem(string refreshToken) => _refreshTokens.TryRemove(refreshToken, out var id) ? id : null;
}

/// <summary>
/// Resolves the caller from JWT claims. In demo mode the user is looked up in the demo store;
/// in Supabase mode it is the profile row from public.users in the current data session.
/// </summary>
public sealed class HttpCurrentUserContext(IHttpContextAccessor accessor, SystemUserScope system, IServiceProvider services) : ICurrentUserContext
{
    public UserDto? User
    {
        get
        {
            if (system.IsActive) return SystemUserScope.SystemUser;
            var principal = accessor.HttpContext?.User;
            if (principal?.Identity?.IsAuthenticated != true) return null;
            if (!Guid.TryParse(principal.FindFirstValue(RentCareClaims.Subject) ?? principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;

            if (services.GetService<DemoDataStore>() is { } store)
            {
                lock (store.Sync)
                {
                    var u = store.Users.FirstOrDefault(x => x.Id == id);
                    return u is null ? null : new UserDto(u.Id, u.Email, u.FullName, u.Phone, u.Role, u.AvatarUrl);
                }
            }
            var role = Enum.TryParse<UserRole>(principal.FindFirstValue(RentCareClaims.Role), true, out var r) ? r : UserRole.Tenant;
            return new UserDto(id, principal.FindFirstValue(RentCareClaims.Email) ?? "", principal.FindFirstValue(RentCareClaims.Name) ?? "", null, role);
        }
    }
}
