using System.Net.Http.Headers;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;
using RentCare.Infrastructure.Server.Supabase;

namespace RentCare.Infrastructure.Server.Background;

/// <summary>Bounded in-process work queue (Channel). Swap for Hangfire/Quartz/Azure Queues if durability is needed.</summary>
public sealed class BackgroundTaskQueue : IBackgroundTaskQueue
{
    private readonly Channel<(string, Func<IServiceProvider, CancellationToken, ValueTask>)> _channel =
        Channel.CreateBounded<(string, Func<IServiceProvider, CancellationToken, ValueTask>)>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.Wait });

    public int Count => _channel.Reader.Count;

    public ValueTask QueueAsync(Func<IServiceProvider, CancellationToken, ValueTask> workItem, string name, CancellationToken ct = default) =>
        _channel.Writer.WriteAsync((name, workItem), ct);

    public async ValueTask<(string Name, Func<IServiceProvider, CancellationToken, ValueTask> Work)> DequeueAsync(CancellationToken ct) =>
        await _channel.Reader.ReadAsync(ct);
}

/// <summary>Executes queued work items in a fresh DI scope with error isolation.</summary>
public sealed class QueuedHostedService(IBackgroundTaskQueue queue, IServiceScopeFactory scopes, ILogger<QueuedHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var (name, work) = await queue.DequeueAsync(stoppingToken);
                using var scope = scopes.CreateScope();
                await work(scope.ServiceProvider, stoppingToken);
                logger.LogInformation("Background job '{Job}' completed", name);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { logger.LogError(ex, "Background job failed"); }
        }
    }
}

/// <summary>
/// Scheduled task: every interval, finds requests that breached their response target and queues reminder emails to managers.
/// Runs against whichever IMaintenanceRequestService is registered (demo or database).
/// </summary>
public sealed class MaintenanceReminderService(IServiceScopeFactory scopes, IBackgroundTaskQueue queue, ILogger<MaintenanceReminderService> logger, TimeSpan? interval = null) : BackgroundService
{
    private readonly TimeSpan _interval = interval ?? TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval);
        do
        {
            try { await ScanAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Reminder scan failed"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<int> ScanAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var system = scope.ServiceProvider.GetRequiredService<SystemUserScope>();
        system.Enter();
        if (scope.ServiceProvider.GetService<SupabaseDataSession>() is { } session) await session.OpenReadAsync(ct);
        var requests = scope.ServiceProvider.GetRequiredService<IMaintenanceRequestService>();
        var open = await requests.QueryAsync(new MaintenanceQuery { OpenOnly = true, PageSize = 200 }, ct);
        var overdue = open.Items.Where(r => r.IsOverdue(DateTimeOffset.UtcNow)).ToList();
        foreach (var r in overdue)
        {
            await queue.QueueAsync(async (sp, token) =>
            {
                var email = sp.GetRequiredService<IEmailSender>();
                await email.SendAsync(new EmailMessage("managers@rentcare.local", $"[RentCare] {r.ReferenceNumber} is overdue",
                    $"<p><b>{r.Title}</b> ({r.Priority}) at {r.PropertyName} {r.UnitNumber} has been waiting since {r.CreatedAt:g}.</p>"), token);
            }, $"reminder:{r.ReferenceNumber}", ct);
        }
        if (overdue.Count > 0) logger.LogInformation("Queued {Count} overdue reminders", overdue.Count);
        return overdue.Count;
    }
}

/// <summary>Lets background jobs act as a system manager account when calling user-scoped services.</summary>
public sealed class SystemUserScope
{
    public static readonly UserDto SystemUser = new(Guid.Parse("00000000-0000-0000-0000-000000000001"), "system@rentcare.local", "RentCare System", null, UserRole.Admin);
    public bool IsActive { get; private set; }
    public void Enter() => IsActive = true;
}

/// <summary>Development email sender: logs instead of sending. Replace with SMTP/SendGrid/Resend (handoff §J).</summary>
public sealed class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        logger.LogInformation("EMAIL (not sent — dev sender) to {To}: {Subject}", message.To, message.Subject);
        return Task.CompletedTask;
    }
}

public sealed class SupabaseOptions
{
    /// <summary>https://&lt;project-ref&gt;.supabase.co — from env SUPABASE__URL.</summary>
    public string? Url { get; set; }
    /// <summary>Public anon key (safe for clients).</summary>
    public string? AnonKey { get; set; }
    /// <summary>Service-role key. SERVER ONLY. Never ship to clients.</summary>
    /// <summary>Keys never contain whitespace, so line breaks picked up while copying are dropped.</summary>
    public string? ServiceRoleKey
    {
        get;
        set => field = value is null ? null : string.Concat(value.Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c)));
    }
    /// <summary>Only for projects that still sign tokens with the legacy shared secret. Leave empty to use the project's public signing keys.</summary>
    public string? JwtSecret { get; set; }
    /// <summary>Session pooler host, e.g. aws-0-eu-west-1.pooler.supabase.com (Render has no IPv6, so the direct host does not work).</summary>
    public string? DbHost { get; set; }
    public int DbPort { get; set; } = 5432;
    public string? DbUser { get; set; }
    public string? DbPassword { get; set; }
    /// <summary>Adds the sample portfolio when the database has no properties.</summary>
    public bool SeedDemoData { get; set; }
    /// <summary>Password of the three sample sign-in accounts.</summary>
    public string? SeedPassword { get; set; }
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Url) && !string.IsNullOrWhiteSpace(ServiceRoleKey);
}

/// <summary>
/// Supabase Storage REST client (POST /storage/v1/object/{bucket}/{path}, POST /storage/v1/object/sign/{bucket}/{path}).
/// </summary>
public sealed class SupabaseFileStorage(HttpClient http, SupabaseOptions options) : IFileStorage
{
    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        if (!options.IsConfigured) throw new InvalidOperationException("Supabase is not configured (SUPABASE__URL / SUPABASE__SERVICEROLEKEY).");
        var req = new HttpRequestMessage(method, $"{options.Url!.TrimEnd('/')}/storage/v1/{path}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ServiceRoleKey);
        req.Headers.Add("apikey", options.ServiceRoleKey);
        return req;
    }

    public async Task<string> UploadAsync(string bucket, string path, Stream content, string contentType, CancellationToken ct = default)
    {
        using var req = Request(HttpMethod.Post, $"object/{bucket}/{path}");
        req.Content = new StreamContent(content);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        req.Headers.Add("x-upsert", "false");
        using var res = await http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        return path;
    }

    public async Task<string> GetSignedUrlAsync(string bucket, string path, TimeSpan expiresIn, CancellationToken ct = default)
    {
        using var req = Request(HttpMethod.Post, $"object/sign/{bucket}/{path}");
        req.Content = System.Net.Http.Json.JsonContent.Create(new { expiresIn = (int)expiresIn.TotalSeconds });
        using var res = await http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        var body = await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<SignedUrl>(res.Content, ct);
        return $"{options.Url!.TrimEnd('/')}/storage/v1{body!.SignedURL}";
    }

    /// <summary>Signs many files in one call. Files that do not exist are left out.</summary>
    public async Task<Dictionary<string, string>> GetSignedUrlsAsync(string bucket, IReadOnlyCollection<string> paths, TimeSpan expiresIn, CancellationToken ct = default)
    {
        var result = new Dictionary<string, string>();
        foreach (var batch in paths.Distinct().Chunk(500))
        {
            using var req = Request(HttpMethod.Post, $"object/sign/{bucket}");
            req.Content = System.Net.Http.Json.JsonContent.Create(new { expiresIn = (int)expiresIn.TotalSeconds, paths = batch });
            using var res = await http.SendAsync(req, ct);
            res.EnsureSuccessStatusCode();
            foreach (var item in await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<List<SignedPath>>(res.Content, ct) ?? [])
                if (item is { Path: { } path, SignedURL: { } url }) result[path] = $"{options.Url!.TrimEnd('/')}/storage/v1{url}";
        }
        return result;
    }

    private sealed record SignedPath(string? Path, string? SignedURL, string? Error);

    public async Task DeleteAsync(string bucket, string path, CancellationToken ct = default)
    {
        using var req = Request(HttpMethod.Delete, $"object/{bucket}/{path}");
        using var res = await http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
    }

    private sealed record SignedUrl(string SignedURL);
}
