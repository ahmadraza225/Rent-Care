using RentCare.Application.Contracts;
using RentCare.Domain.Enums;

namespace RentCare.Application.Interfaces;

// ───────────── Caching ─────────────
public interface ICacheService
{
    Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan? ttl = null, CancellationToken ct = default);
    void Remove(string key);
    void RemoveByPrefix(string prefix);
}

public static class CacheKeys
{
    public const string Properties = "properties:";
    public const string Units = "units:";
    public const string Dashboard = "dashboard:";
    public static string Property(Guid id) => $"{Properties}{id}";
    public static string PropertyList(string? search) => $"{Properties}list:{search}";
    public static string UnitsForProperty(Guid propertyId) => $"{Units}property:{propertyId}";
    public static string ManagerDashboard => $"{Dashboard}manager";
}

// ───────────── Offline storage (SQLite on mobile) ─────────────
public static class OfflineCollections
{
    public const string CurrentUser = "current_user";
    public const string MyHome = "my_home";
    public const string Properties = "properties";
    public const string MaintenanceRequests = "maintenance_requests";
    public const string WorkerJobs = "worker_jobs";
    public const string Notices = "notices";
}

public sealed record PendingOperation(
    Guid Id, string OperationType, string EntityType, Guid? EntityId, string PayloadJson, DateTimeOffset CreatedAt, int Attempts, string? LastError);

public interface IOfflineStore
{
    Task InitializeAsync(CancellationToken ct = default);
    Task SaveAsync<T>(string collection, string key, T value, CancellationToken ct = default);
    Task SaveManyAsync<T>(string collection, IEnumerable<(string Key, T Value)> items, CancellationToken ct = default);
    Task<T?> GetAsync<T>(string collection, string key, CancellationToken ct = default);
    Task<IReadOnlyList<T>> GetAllAsync<T>(string collection, CancellationToken ct = default);
    Task<DateTimeOffset?> GetLastUpdatedAsync(string collection, CancellationToken ct = default);
    Task RemoveAsync(string collection, string key, CancellationToken ct = default);
    Task ClearAsync(CancellationToken ct = default);

    // Outbox for writes made while offline
    Task EnqueueAsync(PendingOperation operation, CancellationToken ct = default);
    Task<IReadOnlyList<PendingOperation>> GetPendingAsync(CancellationToken ct = default);
    Task MarkCompletedAsync(Guid operationId, CancellationToken ct = default);
    Task MarkFailedAsync(Guid operationId, string error, CancellationToken ct = default);
}

public sealed record SyncResult(int Pushed, int Failed, int CollectionsRefreshed, DateTimeOffset CompletedAt, string? Message = null);

public interface ISyncService
{
    bool IsOnline { get; }
    DateTimeOffset? LastSyncedAt { get; }
    event Action? SyncStateChanged;
    /// <summary>Pushes the outbox, then refreshes cached collections for the signed-in user.</summary>
    Task<SyncResult> SyncAsync(CancellationToken ct = default);
}

// ───────────── Real-time (SignalR) ─────────────
/// <summary>Hub route, method names and payloads shared by RentCare.Api (server) and the clients.</summary>
public static class RealtimeContract
{
    public const string HubPath = "/hubs/maintenance";
    public const string RequestCreated = "RequestCreated";
    public const string WorkerAssigned = "WorkerAssigned";
    public const string WorkOrderStatusChanged = "WorkOrderStatusChanged";
    public const string RepairCompleted = "RepairCompleted";
    public const string NotificationCreated = "NotificationCreated";

    public static string UserGroup(Guid userId) => $"user:{userId}";
    public static string RoleGroup(UserRole role) => $"role:{role}";
    public static string PropertyGroup(Guid propertyId) => $"property:{propertyId}";
}

public abstract record RealtimeEvent(DateTimeOffset OccurredAt);
public sealed record RequestCreatedEvent(Guid RequestId, string ReferenceNumber, string Title, Priority Priority, Guid PropertyId, DateTimeOffset OccurredAt) : RealtimeEvent(OccurredAt);
public sealed record WorkerAssignedEvent(Guid RequestId, Guid WorkOrderId, Guid WorkerId, Guid WorkerUserId, string ReferenceNumber, DateTimeOffset? ScheduledFor, DateTimeOffset OccurredAt) : RealtimeEvent(OccurredAt);
public sealed record WorkOrderStatusChangedEvent(Guid RequestId, Guid? WorkOrderId, RequestStatus Status, string ReferenceNumber, DateTimeOffset OccurredAt) : RealtimeEvent(OccurredAt);
public sealed record RepairCompletedEvent(Guid RequestId, Guid WorkOrderId, string ReferenceNumber, DateTimeOffset OccurredAt) : RealtimeEvent(OccurredAt);
public sealed record NotificationCreatedEvent(Guid UserId, NotificationDto Notification, DateTimeOffset OccurredAt) : RealtimeEvent(OccurredAt);

/// <summary>Server-side: pushes events to connected clients (SignalR hub context in the API; in-process bus in demo mode).</summary>
public interface IRealtimeNotifier
{
    Task PublishAsync(RealtimeEvent evt, IEnumerable<string> groups, CancellationToken ct = default);
}

/// <summary>Raised by the client itself after a lost connection is back: anything on screen may be out of date.</summary>
public sealed record ConnectionRestoredEvent(DateTimeOffset OccurredAt) : RealtimeEvent(OccurredAt);

/// <summary>Client-side: receives events.</summary>
public interface IRealtimeClient
{
    bool IsConnected { get; }
    string ConnectionMode { get; }
    event Action<RealtimeEvent>? EventReceived;
    Task ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
}

// ───────────── Background processing ─────────────
public interface IBackgroundTaskQueue
{
    ValueTask QueueAsync(Func<IServiceProvider, CancellationToken, ValueTask> workItem, string name, CancellationToken ct = default);
    ValueTask<(string Name, Func<IServiceProvider, CancellationToken, ValueTask> Work)> DequeueAsync(CancellationToken ct);
    int Count { get; }
}

public sealed record EmailMessage(string To, string Subject, string HtmlBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

public interface IPushNotificationSender
{
    Task SendAsync(Guid userId, string title, string body, IDictionary<string, string>? data = null, CancellationToken ct = default);
}

// ───────────── File storage (Supabase Storage) ─────────────
public static class StorageBuckets
{
    public const string MaintenancePhotos = "maintenance-photos";
    public const string Documents = "documents";
    public const string Avatars = "avatars";
}

public interface IFileStorage
{
    Task<string> UploadAsync(string bucket, string path, Stream content, string contentType, CancellationToken ct = default);
    Task<string> GetSignedUrlAsync(string bucket, string path, TimeSpan expiresIn, CancellationToken ct = default);
    Task DeleteAsync(string bucket, string path, CancellationToken ct = default);
}

// ───────────── RAG ─────────────
public sealed record KnowledgeChunk(Guid DocumentId, string DocumentTitle, string Text, double Score);

public interface IKnowledgeRetriever
{
    Task<IReadOnlyList<KnowledgeChunk>> SearchAsync(string query, UserRole audience, int top = 4, CancellationToken ct = default);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
