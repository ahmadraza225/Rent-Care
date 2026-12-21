using System.Text.Json;
using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.Offline;

/// <summary>Operation types stored in the outbox.</summary>
public static class OfflineOperations
{
    public const string WorkOrderNote = "workorder.note";
    public const string RequestComment = "request.comment";
}

/// <summary>
/// Synchronisation strategy (mobile):
///   1. Push: replay pending_ops in creation order through the normal services. Validation failures are
///      marked failed (kept for review); network failures stop the run and are retried next time.
///   2. Pull: refresh the cached snapshots for the signed-in user's role.
/// Conflict policy: server wins for reads; queued writes are append-only (notes/comments), so they cannot conflict.
/// </summary>
public sealed class OfflineSyncService(
    IOfflineStore store, IAuthService auth, IMaintenanceRequestService requests, IWorkOrderService workOrders,
    ITenantService tenants, INoticeService notices) : ISyncService
{
    public bool IsOnline { get; private set; } = true;
    public DateTimeOffset? LastSyncedAt { get; private set; }
    public event Action? SyncStateChanged;

    public async Task<SyncResult> SyncAsync(CancellationToken ct = default)
    {
        if (auth.CurrentUser is not { } me) return new SyncResult(0, 0, 0, DateTimeOffset.UtcNow, "Not signed in.");
        int pushed = 0, failed = 0, refreshed = 0;
        try
        {
            foreach (var op in await store.GetPendingAsync(ct))
            {
                try
                {
                    await ReplayAsync(op, ct);
                    await store.MarkCompletedAsync(op.Id, ct);
                    pushed++;
                }
                catch (RentCareException ex) when (ex.Code != "network_error")
                {
                    await store.MarkFailedAsync(op.Id, ex.Message, ct);
                    failed++;
                }
            }

            await store.SaveAsync(OfflineCollections.CurrentUser, "me", me, ct);
            switch (me.Role)
            {
                case UserRole.Tenant:
                    await store.SaveAsync(OfflineCollections.MyHome, "me", await tenants.GetMyHomeAsync(ct), ct);
                    var mine = await requests.QueryAsync(new MaintenanceQuery { PageSize = 100 }, ct);
                    await store.SaveManyAsync(OfflineCollections.MaintenanceRequests, mine.Items.Select(r => (r.Id.ToString(), r)), ct);
                    await store.SaveManyAsync(OfflineCollections.Notices, (await notices.GetForMeAsync(ct)).Select(n => (n.Id.ToString(), n)), ct);
                    refreshed = 3;
                    break;
                case UserRole.Worker:
                    var jobs = await workOrders.GetMyJobsAsync(includeClosed: false, ct);
                    await store.SaveManyAsync(OfflineCollections.WorkerJobs, jobs.Select(j => (j.Id.ToString(), j)), ct);
                    refreshed = 1;
                    break;
            }
            IsOnline = true;
            LastSyncedAt = DateTimeOffset.UtcNow;
            return new SyncResult(pushed, failed, refreshed, LastSyncedAt.Value);
        }
        catch (RentCareException ex) when (ex.Code == "network_error")
        {
            IsOnline = false;
            return new SyncResult(pushed, failed, refreshed, DateTimeOffset.UtcNow, "Offline — showing saved data.");
        }
        finally
        {
            SyncStateChanged?.Invoke();
        }
    }

    /// <summary>Queue a worker note while offline. It is sent on the next successful sync.</summary>
    public Task QueueWorkOrderNoteAsync(Guid workOrderId, string message, CancellationToken ct = default) =>
        store.EnqueueAsync(new PendingOperation(Guid.NewGuid(), OfflineOperations.WorkOrderNote, "WorkOrder", workOrderId,
            JsonSerializer.Serialize(new { message }), DateTimeOffset.UtcNow, 0, null), ct);

    private async Task ReplayAsync(PendingOperation op, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(op.PayloadJson);
        switch (op.OperationType)
        {
            case OfflineOperations.WorkOrderNote:
                await workOrders.AddUpdateAsync(op.EntityId!.Value, doc.RootElement.GetProperty("message").GetString()!, ct);
                break;
            case OfflineOperations.RequestComment:
                await requests.AddNoteAsync(op.EntityId!.Value, new AddNoteRequest { Body = doc.RootElement.GetProperty("body").GetString()!, IsInternal = false }, ct);
                break;
            default:
                throw new RentCareException($"Unknown offline operation '{op.OperationType}'.", "unknown_operation");
        }
    }
}
