using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using RentCare.Api.Auth;
using RentCare.Api.Realtime;
using RentCare.Application.Interfaces;
using RentCare.Infrastructure;
using RentCare.Infrastructure.AI;
using RentCare.Infrastructure.Demo;
using RentCare.Infrastructure.Server.Background;
using RentCare.Infrastructure.Server.Persistence;
using RentCare.Infrastructure.Server.Supabase;

namespace RentCare.Api.Supabase;

/// <summary>Everything RentCare:DataMode = "Supabase" adds to the API.</summary>
public static class SupabaseSetup
{
    /// <summary>Put on endpoints that change nothing in the database (or manage their own data session).</summary>
    public sealed class NoDataTransaction;

    /// <summary>Put on POST endpoints that only read.</summary>
    public sealed class ReadOnlyPost;

    public static void AddSupabaseData(this IServiceCollection services, IConfiguration config, SupabaseOptions options)
    {
        if (!options.IsConfigured)
            throw new InvalidOperationException("RentCare:DataMode is 'Supabase' but Supabase__Url and Supabase__ServiceRoleKey are not set.");
        var key = options.ServiceRoleKey!;
        if (!(key.StartsWith("sb_secret_") || key.StartsWith("eyJ")) || key.LastIndexOf("sb_secret_", StringComparison.Ordinal) > 0)
            throw new InvalidOperationException("Supabase__ServiceRoleKey must be exactly one secret key (sb_secret_...) from Supabase > Project Settings > API Keys.");

        services.AddSingleton(NpgsqlDataSource.Create(ConnectionString(config, options)));
        services.AddDbContextFactory<RentCareDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()));
        services.AddHttpClient<SupabaseAuthClient>();
        services.AddHttpClient<SupabaseFileStorage>();
        services.AddSingleton<SupabaseSnapshotCache>();
        services.AddSingleton<SupabaseSigningKeys>();
        services.AddScoped<BufferedRealtimeNotifier>();
        services.AddScoped<SupabaseDataSession>();
        services.AddTransient<SupabaseBootstrapper>();

        // The business services run unchanged on the data of the current request
        services.AddScoped(sp => sp.GetRequiredService<SupabaseDataSession>().Store);
        services.AddSingleton(new DemoOptions { LatencyMs = 0 });
        services.AddDemoApplicationServices(scoped: true);
        services.AddSingleton<SignalRRealtimeNotifier>();
        services.AddScoped<IRealtimeNotifier>(sp => sp.GetRequiredService<BufferedRealtimeNotifier>());
        services.AddScoped<IKnowledgeRetriever>(sp => new LexicalKnowledgeRetriever(() => sp.GetRequiredService<DemoDataStore>().Documents));
        services.AddScoped<IAuthBackend, SupabaseAuthBackend>();
    }

    private static string ConnectionString(IConfiguration config, SupabaseOptions options)
    {
        if (config.GetConnectionString("Supabase") is { Length: > 0 } configured) return configured;
        if (string.IsNullOrWhiteSpace(options.DbHost) || string.IsNullOrWhiteSpace(options.DbUser) || string.IsNullOrWhiteSpace(options.DbPassword))
            throw new InvalidOperationException("Set Supabase__DbHost, Supabase__DbUser and Supabase__DbPassword (or ConnectionStrings__Supabase).");
        return new NpgsqlConnectionStringBuilder
        {
            Host = options.DbHost, Port = options.DbPort, Username = options.DbUser, Password = options.DbPassword.Trim(), Database = "postgres",
            SslMode = SslMode.Require, MaxPoolSize = 8, Timeout = 15, CommandTimeout = 30, KeepAlive = 30
        }.ConnectionString;
    }

    public static void ConfigureSupabaseTokens(this JwtBearerOptions o, SupabaseOptions options)
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = $"{options.Url!.TrimEnd('/')}/auth/v1", ValidAudience = "authenticated", ValidateIssuerSigningKey = true,
            NameClaimType = RentCareClaims.Name, RoleClaimType = RentCareClaims.Role, ClockSkew = TimeSpan.FromMinutes(1)
        };
        o.Events = new JwtBearerEvents
        {
            OnMessageReceived = async ctx =>
            {
                ReadHubToken(ctx);
                if (ctx.Token is null && ctx.Request.Headers.Authorization.Count == 0) return; // signing in or loading the site needs no keys
                var keys = await ctx.HttpContext.RequestServices.GetRequiredService<SupabaseSigningKeys>().GetAsync(ctx.HttpContext.RequestAborted);
                ctx.Options.TokenValidationParameters.IssuerSigningKeys = keys;
            },
            // A Supabase token only says "authenticated": the RentCare role comes from public.users
            OnTokenValidated = async ctx =>
            {
                var identity = (System.Security.Claims.ClaimsIdentity)ctx.Principal!.Identity!;
                if (!Guid.TryParse(identity.FindFirst(RentCareClaims.Subject)?.Value, out var id)) { ctx.Fail("Token has no user id."); return; }
                var session = ctx.HttpContext.RequestServices.GetRequiredService<SupabaseDataSession>();
                await session.OpenReadAsync(ctx.HttpContext.RequestAborted);
                var user = session.Store.Users.FirstOrDefault(u => u.Id == id && u.IsActive);
                if (user is null) { ctx.Fail("This account has no active RentCare profile."); return; }
                foreach (var claim in identity.Claims.Where(c => c.Type is RentCareClaims.Role or RentCareClaims.Name or RentCareClaims.Email).ToList())
                    identity.RemoveClaim(claim);
                identity.AddClaims([new(RentCareClaims.Role, user.Role.ToString()), new(RentCareClaims.Name, user.FullName), new(RentCareClaims.Email, user.Email)]);
            }
        };
    }

    /// <summary>SignalR sends the token in the query string for WebSockets.</summary>
    public static void ReadHubToken(MessageReceivedContext ctx)
    {
        var token = ctx.Request.Query["access_token"];
        if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments(RealtimeContract.HubPath)) ctx.Token = token;
    }

    /// <summary>Opens a transaction for authorised API writes. Runs after authorisation, before services are created.</summary>
    public static void UseSupabaseTransactions(this WebApplication app) => app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api") && ctx.GetEndpoint() is { } endpoint && endpoint.Metadata.GetMetadata<NoDataTransaction>() is null)
        {
            var session = ctx.RequestServices.GetRequiredService<SupabaseDataSession>();
            if (HttpMethods.IsGet(ctx.Request.Method) || endpoint.Metadata.GetMetadata<ReadOnlyPost>() is not null) await session.OpenReadAsync(ctx.RequestAborted);
            else await session.OpenWriteAsync(ctx.RequestAborted);
        }
        await next(ctx);
    });

    /// <summary>Commits after the handler succeeded but before the response is written, so a client never sees unsaved data.</summary>
    public static async ValueTask<object?> CommitFilter(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var result = await next(context);
        if (context.HttpContext.RequestServices.GetService<SupabaseDataSession>() is { } session)
            await CommitAndPublishAsync(session, context.HttpContext);
        return result;
    }

    public static async Task CommitAndPublishAsync(SupabaseDataSession session, HttpContext http)
    {
        await session.CommitAsync(http.RequestAborted);
        var notifier = http.RequestServices.GetRequiredService<SignalRRealtimeNotifier>();
        foreach (var (evt, groups) in session.TakeEvents())
            try { await notifier.PublishAsync(evt, groups, CancellationToken.None); }
            catch (Exception ex) { http.RequestServices.GetRequiredService<ILogger<SupabaseDataSession>>().LogWarning(ex, "Realtime event was not delivered"); }
    }
}

/// <summary>Public keys that verify Supabase access tokens, refreshed every ten minutes.</summary>
public sealed class SupabaseSigningKeys(IHttpClientFactory http, SupabaseOptions options)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<SecurityKey> _keys = [];
    private DateTimeOffset _loadedAt;

    public async Task<IReadOnlyList<SecurityKey>> GetAsync(CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(options.JwtSecret)) return [new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.JwtSecret))];
        if (Fresh) return _keys;
        await _gate.WaitAsync(ct);
        try
        {
            if (Fresh) return _keys;
            // Not cancelled with the request: other requests are waiting for the same keys
            using var client = http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            var json = await client.GetStringAsync($"{options.Url!.TrimEnd('/')}/auth/v1/.well-known/jwks.json", CancellationToken.None);
            _keys = new JsonWebKeySet(json).GetSigningKeys().ToList();
            _loadedAt = DateTimeOffset.UtcNow;
            return _keys;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && _keys.Count > 0)
        {
            _loadedAt = DateTimeOffset.UtcNow.AddMinutes(-9); // keep working through an outage and try again in a minute
            return _keys;
        }
        finally { _gate.Release(); }
    }

    private bool Fresh => _keys.Count > 0 && DateTimeOffset.UtcNow - _loadedAt < TimeSpan.FromMinutes(10);
}
