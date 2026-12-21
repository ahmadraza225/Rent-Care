using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.IdentityModel.Tokens;
using RentCare.Api.Auth;
using RentCare.Api.Endpoints;
using RentCare.Api.Realtime;
using RentCare.Application.Common;
using RentCare.Application.Interfaces;
using RentCare.Infrastructure;
using RentCare.Infrastructure.AI;
using RentCare.Infrastructure.Caching;
using RentCare.Infrastructure.Demo;
using RentCare.Infrastructure.Http;
using RentCare.Infrastructure.Server.AI;
using RentCare.Infrastructure.Server.Background;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// "Demo"     → in-memory demo store (default; no database needed)
// "Supabase" → Ahmed: register EF Core / Supabase-backed services (see docs/AHMED_BACKEND_HANDOFF.md §K)
var dataMode = config["RentCare:DataMode"] ?? "Demo";
var supabase = config.GetSection("Supabase").Get<SupabaseOptions>() ?? new SupabaseOptions();
var aiOptions = config.GetSection("AI").Get<AiOptions>() ?? new AiOptions();

builder.Services.Configure<JsonOptions>(o => RentCareJson.Configure(o.SerializerOptions));
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ICacheService, MemoryCacheService>();
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton(supabase);
builder.Services.AddSingleton(aiOptions);
builder.Services.AddScoped<SystemUserScope>();
builder.Services.AddScoped<ICurrentUserContext, HttpCurrentUserContext>();

// Real-time
builder.Services.AddSignalR().AddJsonProtocol(o => RentCareJson.Configure(o.PayloadSerializerOptions));
builder.Services.AddSingleton<IRealtimeNotifier, SignalRRealtimeNotifier>();
builder.Services.AddSingleton<IRealtimeClient, NullRealtimeClient>();

// Background processing
builder.Services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();
builder.Services.AddHostedService<QueuedHostedService>();
builder.Services.AddHostedService<MaintenanceReminderService>();
builder.Services.AddSingleton<IEmailSender, LoggingEmailSender>();
builder.Services.AddHttpClient<IFileStorage, SupabaseFileStorage>();

// Data services
var tokens = new DemoTokenService(config);
builder.Services.AddSingleton(tokens);
if (dataMode.Equals("Demo", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton<DemoDataStore>();
    builder.Services.AddSingleton(new DemoOptions { LatencyMs = 0 });
    builder.Services.AddDemoApplicationServices(scoped: true);
    builder.Services.AddSingleton<IKnowledgeRetriever>(sp =>
    {
        var store = sp.GetRequiredService<DemoDataStore>();
        return new LexicalKnowledgeRetriever(() => { lock (store.Sync) return store.Documents.ToList(); });
    });
}
else
{
    throw new InvalidOperationException(
        $"RentCare:DataMode '{dataMode}' is not implemented yet. Register the EF Core/Supabase implementations of the " +
        "Application interfaces here (see docs/AHMED_BACKEND_HANDOFF.md, checklist step 6), or set RentCare__DataMode=Demo.");
}

// AI: Semantic Kernel when a provider + key are configured, otherwise retrieval-only answers
if (SemanticKernelSetup.TryBuildKernel(aiOptions) is { } kernel)
{
    builder.Services.AddSingleton(kernel);
    builder.Services.AddScoped<IAIService, SemanticKernelAIService>();
}
else
{
    builder.Services.AddScoped<IAIService, RetrievalOnlyAIService>();
}

// Authentication: demo-issued JWTs, or Supabase JWTs when SUPABASE__JWTSECRET is set
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    var useSupabase = !string.IsNullOrWhiteSpace(supabase.JwtSecret);
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = useSupabase ? $"{supabase.Url?.TrimEnd('/')}/auth/v1" : DemoTokenService.Issuer,
        ValidateAudience = true,
        ValidAudience = useSupabase ? "authenticated" : DemoTokenService.Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = useSupabase ? new SymmetricSecurityKey(Encoding.UTF8.GetBytes(supabase.JwtSecret!)) : tokens.SigningKey,
        NameClaimType = RentCareClaims.Name,
        RoleClaimType = RentCareClaims.Role,
        ClockSkew = TimeSpan.FromMinutes(1)
    };
    // SignalR sends the token in the query string for WebSockets
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            var token = ctx.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments(RealtimeContract.HubPath)) ctx.Token = token;
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(RentCareClaims.StaffPolicy, p => p.RequireClaim(RentCareClaims.Role, "Manager", "Admin"))
    .AddPolicy(RentCareClaims.WorkerPolicy, p => p.RequireClaim(RentCareClaims.Role, "Worker"))
    .AddPolicy(RentCareClaims.TenantPolicy, p => p.RequireClaim(RentCareClaims.Role, "Tenant"));

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(config.GetSection("Cors:Origins").Get<string[]>() ?? ["https://localhost:7200", "http://localhost:5200", "http://localhost:5210"])
    .AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();

// RentCareException → RFC 7807 problem details (+ field errors for validation)
app.UseExceptionHandler(handler => handler.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, title, code) = ex switch
    {
        RentCareException rc => (rc.StatusCode, rc.Message, rc.Code),
        BadHttpRequestException bad => (400, bad.Message, "bad_request"),
        _ => (500, "An unexpected error occurred.", "server_error")
    };
    if (status == 500) app.Logger.LogError(ex, "Unhandled exception");
    ctx.Response.StatusCode = status;
    var problem = new Dictionary<string, object?>
    {
        ["type"] = $"https://rentcare.dev/errors/{code}", ["title"] = title, ["detail"] = title, ["status"] = status, ["code"] = code,
        ["errors"] = (ex as ValidationFailedException)?.Errors
    };
    await ctx.Response.WriteAsJsonAsync(problem, RentCareJson.Options, "application/problem+json");
}));

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();
app.MapGet("/", () => Results.Redirect("/health"));
app.MapGet("/health", (IServiceProvider sp) => new
{
    status = "ok",
    dataMode,
    supabaseConfigured = supabase.IsConfigured,
    ai = sp.CreateScope().ServiceProvider.GetRequiredService<IAIService>().Mode,
    time = DateTimeOffset.UtcNow
});
app.MapRentCareEndpoints();
app.MapHub<MaintenanceHub>(RealtimeContract.HubPath);

app.Run();

public partial class Program;
