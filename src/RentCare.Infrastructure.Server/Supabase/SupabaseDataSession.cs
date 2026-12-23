using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using RentCare.Application.Common;
using RentCare.Application.Interfaces;
using RentCare.Domain.Entities;
using RentCare.Infrastructure.Demo;
using RentCare.Infrastructure.Server.Background;
using RentCare.Infrastructure.Server.Persistence;

namespace RentCare.Infrastructure.Server.Supabase;

/// <summary>Latest committed data, shared by all read requests. Never mutated after it is published.</summary>
public sealed class SupabaseSnapshotCache
{
    public sealed record Snapshot(DemoDataStore Store, long Version, DateTimeOffset LoadedAt);
    /// <summary>Signed file URLs live for <see cref="UrlLifetime"/>, so a snapshot must be replaced well before that.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);
    public static readonly TimeSpan UrlLifetime = TimeSpan.FromHours(4);

    private Snapshot? _current;
    public SemaphoreSlim LoadGate { get; } = new(1, 1);

    public Snapshot? Get(long version) =>
        Volatile.Read(ref _current) is { } s && s.Version == version && DateTimeOffset.UtcNow - s.LoadedAt < MaxAge ? s : null;
    public void Publish(Snapshot snapshot) => Volatile.Write(ref _current, snapshot);
}

/// <summary>Holds realtime events until the database transaction has committed.</summary>
public sealed class BufferedRealtimeNotifier : IRealtimeNotifier
{
    public List<(RealtimeEvent Event, string[] Groups)> Pending { get; } = [];
    public Task PublishAsync(RealtimeEvent evt, IEnumerable<string> groups, CancellationToken ct = default)
    {
        Pending.Add((evt, groups.ToArray()));
        return Task.CompletedTask;
    }
}

/// <summary>
/// One request's view of the Supabase database.
/// Reads share an in-memory snapshot that is checked against data_version on every request.
/// Writes load a private copy inside a transaction (writers are serialised by the data_version row lock), let the
/// business services change it, and persist the differences in <see cref="CommitAsync"/>. Without a commit everything rolls back.
/// </summary>
public sealed class SupabaseDataSession(
    IDbContextFactory<RentCareDbContext> contexts, SupabaseSnapshotCache cache, SupabaseAuthClient auth, SupabaseFileStorage files,
    BufferedRealtimeNotifier events, ILogger<SupabaseDataSession> logger) : IAsyncDisposable
{
    private RentCareDbContext? _db;
    private IDbContextTransaction? _tx;
    private DemoDataStore? _store;
    private readonly List<Func<Task>> _undo = [];

    public bool IsOpen => _store is not null;
    public DemoDataStore Store => _store ?? throw new InvalidOperationException("The Supabase data session has not been opened for this request.");

    public async Task OpenReadAsync(CancellationToken ct = default)
    {
        if (IsOpen) return;
        await using var db = await contexts.CreateDbContextAsync(ct);
        if (cache.Get(await VersionAsync(db, ct)) is { } hit) { _store = hit.Store; return; }

        await cache.LoadGate.WaitAsync(ct);
        try
        {
            // Repeatable read gives every table the same point in time as the version number
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
            var version = await VersionAsync(db, ct);
            if (cache.Get(version) is { } loaded) { _store = loaded.Store; return; }
            var store = await LoadAsync(db, ct);
            await tx.CommitAsync(ct);
            await SignUrlsAsync(store, ct);
            cache.Publish(new(store, version, DateTimeOffset.UtcNow));
            _store = store;
        }
        finally { cache.LoadGate.Release(); }
    }

    public async Task OpenWriteAsync(CancellationToken ct = default)
    {
        if (_tx is not null) return;
        _db = await contexts.CreateDbContextAsync(ct);
        _tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.SqlQueryRaw<long>("select version as \"Value\" from public.data_version where id = 1 for update").ToListAsync(ct);
        _store = await LoadAsync(_db, ct);
    }

    /// <summary>Persists every change made to <see cref="Store"/> and commits. No-op for read sessions.</summary>
    public async Task CommitAsync(CancellationToken ct = default)
    {
        if (_tx is null) return;
        var db = _db!;
        var store = _store!;
        var removedFiles = new List<string>();
        try
        {
            await SyncUsersAsync(db, store, ct);
            db.ChangeTracker.DetectChanges();
            SyncSet(db, store.Properties);
            SyncSet(db, store.Units);
            SyncSet(db, store.Tenants);
            SyncSet(db, store.Tenancies);
            SyncSet(db, store.Workers);
            SyncSet(db, store.Requests);
            SyncSet(db, store.WorkOrders);
            SyncSet(db, store.Attachments);
            SyncSet(db, store.Notifications);
            SyncSet(db, store.Notices);
            removedFiles.AddRange(SyncSet(db, store.Documents).Select(d => d.StoragePath));
            SyncSet(db, store.AuditLogs);
            await SyncInvitesAsync(db, store, ct);
            await UploadFilesAsync(store, ct);
            await db.SaveChangesAsync(ct);
            var version = await VersionAsync(db, ct);
            // Past this point the outcome must not depend on the caller disconnecting
            await _tx.CommitAsync(CancellationToken.None);
            _undo.Clear();
            await CloseAsync();

            store.AuditLogs.Clear();
            try
            {
                await SignUrlsAsync(store, CancellationToken.None);
                cache.Publish(new(store, version, DateTimeOffset.UtcNow));
            }
            catch (Exception ex) { logger.LogWarning(ex, "Could not refresh the snapshot after a commit; the next read reloads it"); }
        }
        catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException && IsReferenceProblem(ex))
        {
            logger.LogWarning(ex, "Change rejected by a database rule");
            throw new RentCareException("This record is still used by other records, or conflicts with an existing one.", "conflict", 409);
        }

        foreach (var path in removedFiles)
            try { await files.DeleteAsync(StorageBuckets.Documents, path, CancellationToken.None); }
            catch (Exception ex) { logger.LogWarning(ex, "Could not delete stored file"); }
    }

    /// <summary>Marks an invitation as used in this transaction.</summary>
    public async Task UseInviteAsync(string code, CancellationToken ct)
    {
        var invite = await _db!.InviteCodes.FirstAsync(i => i.Code.ToUpper() == code.Trim().ToUpper() && i.UsedAt == null, ct);
        invite.UsedAt = DateTimeOffset.UtcNow;
        Store.InviteCodes.Remove(invite.Code);
    }

    private static async Task SyncInvitesAsync(RentCareDbContext db, DemoDataStore store, CancellationToken ct)
    {
        await db.InviteCodes.Where(i => i.UsedAt == null).LoadAsync(ct);
        var open = db.InviteCodes.Local.Where(i => i.UsedAt is null).ToList();
        db.InviteCodes.RemoveRange(open.Where(i => !store.InviteCodes.ContainsKey(i.Code)));
        foreach (var (code, (role, unitId)) in store.InviteCodes)
            if (open.All(i => !i.Code.Equals(code, StringComparison.OrdinalIgnoreCase))) db.InviteCodes.Add(new InviteCode { Code = code, Role = role, UnitId = unitId });
    }

    private static bool IsReferenceProblem(Exception ex) =>
        ex is InvalidOperationException && ex.Message.Contains("association", StringComparison.OrdinalIgnoreCase)
        || ex.InnerException is Npgsql.PostgresException { SqlState: "23503" or "23505" or "23514" or "23001" };

    internal static Task<long> VersionAsync(RentCareDbContext db, CancellationToken ct) =>
        db.Database.SqlQueryRaw<long>("select version as \"Value\" from public.data_version where id = 1").SingleAsync(ct);

    private static async Task<DemoDataStore> LoadAsync(RentCareDbContext db, CancellationToken ct)
    {
        // Tracking queries: EF also connects the navigation properties the services rely on
        var s = DemoDataStore.CreateEmpty();
        s.Users.AddRange(await db.Users.ToListAsync(ct));
        s.Properties.AddRange(await db.Properties.ToListAsync(ct));
        s.Units.AddRange(await db.Units.ToListAsync(ct));
        s.Tenants.AddRange(await db.Tenants.ToListAsync(ct));
        s.Tenancies.AddRange(await db.Tenancies.ToListAsync(ct));
        s.Workers.AddRange(await db.Workers.ToListAsync(ct));
        s.Requests.AddRange(await db.MaintenanceRequests.OrderBy(r => r.CreatedAt).ToListAsync(ct));
        await db.RequestStatusHistory.LoadAsync(ct);
        await db.RequestNotes.LoadAsync(ct);
        s.WorkOrders.AddRange(await db.WorkOrders.ToListAsync(ct));
        await db.WorkUpdates.LoadAsync(ct);
        s.Attachments.AddRange(await db.RequestAttachments.ToListAsync(ct));
        s.Notifications.AddRange(await db.Notifications.ToListAsync(ct));
        s.Notices.AddRange(await db.PropertyNotices.ToListAsync(ct));
        s.Documents.AddRange(await db.Documents.ToListAsync(ct));
        foreach (var i in await db.InviteCodes.AsNoTracking().Where(i => i.UsedAt == null).ToListAsync(ct))
            s.InviteCodes[i.Code] = (i.Role, i.UnitId);
        s.ContinueReferencesAfter(s.Requests.Select(r => int.TryParse(r.ReferenceNumber.Replace("RC-", ""), out var n) ? n : 0).DefaultIfEmpty().Max());
        return s;
    }

    /// <summary>Tracks added rows and deletes rows the services removed. Returns the removed entities.</summary>
    private static List<T> SyncSet<T>(RentCareDbContext db, List<T> current) where T : class
    {
        var auto = db.ChangeTracker.AutoDetectChangesEnabled;
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            var keep = current.ToHashSet<T>(ReferenceEqualityComparer.Instance);
            var removed = db.ChangeTracker.Entries<T>().Where(e => e.State is not (EntityState.Added or EntityState.Deleted) && !keep.Contains(e.Entity)).Select(e => e.Entity).ToList();
            db.RemoveRange(removed);
            foreach (var entity in current)
                if (db.Entry(entity).State == EntityState.Detached) db.Add(entity);
            return removed;
        }
        finally { db.ChangeTracker.AutoDetectChangesEnabled = auto; }
    }

    /// <summary>Every profile belongs to a Supabase Auth account, so accounts are created/updated together with the row.</summary>
    private async Task SyncUsersAsync(RentCareDbContext db, DemoDataStore store, CancellationToken ct)
    {
        foreach (var user in store.Users)
        {
            var entry = db.Entry(user);
            if (entry.State == EntityState.Detached)
            {
                // Accounts created by a manager get an unknown password; the person sets one with "Forgot password"
                var password = store.RegisteredPasswords.GetValueOrDefault(user.Email) ?? RandomPassword();
                await auth.CreateUserAsync(user.Id, user.Email, password, user.FullName, ct);
                _undo.Add(() => auth.DeleteUserAsync(user.Id, CancellationToken.None));
                db.Attach(user).State = EntityState.Modified; // the on_auth_user_created trigger inserted the row
            }
            else if (entry.OriginalValues.GetValue<string>(nameof(User.Email)) is var old && !string.Equals(old, user.Email, StringComparison.OrdinalIgnoreCase))
            {
                await auth.UpdateUserAsync(user.Id, new { email = user.Email, email_confirm = true }, ct);
                _undo.Add(() => auth.UpdateUserAsync(user.Id, new { email = old, email_confirm = true }, CancellationToken.None));
            }
        }
        store.RegisteredPasswords.Clear();
    }

    public static string RandomPassword() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)) + "aA1!";

    private async Task UploadFilesAsync(DemoDataStore store, CancellationToken ct)
    {
        foreach (var a in store.Attachments.Where(a => _db!.Entry(a).State == EntityState.Added && a.Url is not null
                     && a.ContentType != "image/svg+xml")) // sample drawings stay in the row; people can only upload the types in AllowedImageTypes
        {
            var bytes = Convert.FromBase64String(a.Url![(a.Url!.IndexOf(',') + 1)..]);
            await UploadAsync(StorageBuckets.MaintenancePhotos, a.StoragePath, bytes, a.ContentType, ct);
            a.Url = null;
        }
        foreach (var d in store.Documents.Where(d => d.PendingContent is not null))
        {
            await UploadAsync(StorageBuckets.Documents, d.StoragePath, d.PendingContent!, d.ContentType, ct);
            d.PendingContent = null;
        }
    }

    private async Task UploadAsync(string bucket, string path, byte[] bytes, string contentType, CancellationToken ct)
    {
        using var stream = new MemoryStream(bytes);
        await files.UploadAsync(bucket, path, stream, contentType, ct);
        _undo.Add(() => files.DeleteAsync(bucket, path, CancellationToken.None));
    }

    private async Task SignUrlsAsync(DemoDataStore store, CancellationToken ct)
    {
        var photos = store.Attachments.Where(a => a.Url is null || !a.Url.StartsWith("data:")).ToList();
        var photoUrls = await files.GetSignedUrlsAsync(StorageBuckets.MaintenancePhotos, photos.Select(a => a.StoragePath).ToList(), SupabaseSnapshotCache.UrlLifetime, ct);
        foreach (var a in photos) a.Url = photoUrls.GetValueOrDefault(a.StoragePath);
        var docUrls = await files.GetSignedUrlsAsync(StorageBuckets.Documents, store.Documents.Select(d => d.StoragePath).ToList(), SupabaseSnapshotCache.UrlLifetime, ct);
        foreach (var d in store.Documents) d.Url = docUrls.GetValueOrDefault(d.StoragePath);
    }

    private async Task CloseAsync()
    {
        if (_tx is not null) await _tx.DisposeAsync(); // rolls back when not committed
        if (_db is not null) await _db.DisposeAsync();
        _tx = null; _db = null;
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        for (var i = _undo.Count - 1; i >= 0; i--)
            try { await _undo[i](); }
            catch (Exception ex) { logger.LogError(ex, "Could not undo an external change after a failed request"); }
        _undo.Clear();
    }

    /// <summary>Events to publish now that the data is committed.</summary>
    public IReadOnlyList<(RealtimeEvent Event, string[] Groups)> TakeEvents()
    {
        var items = events.Pending.ToArray();
        events.Pending.Clear();
        return items;
    }
}
