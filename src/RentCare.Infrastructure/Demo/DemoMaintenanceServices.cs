using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Entities;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.Demo;

/// <summary>
/// Creates notifications for workflow events and publishes the matching real-time events.
/// The production backend does the same work in the API (see AHMED_BACKEND_HANDOFF.md §G).
/// </summary>
public sealed class DemoWorkflowEvents(DemoDataStore store, IRealtimeNotifier notifier)
{
    private readonly List<(RealtimeEvent Evt, string[] Groups)> _pending = new();

    /// <summary>Call inside the store lock. Events are queued and flushed after the lock is released.</summary>
    public void NotifyUser(Guid userId, NotificationType type, string title, string message, Guid? requestId)
    {
        var n = store.Notify(userId, type, title, message, requestId);
        lock (_pending) _pending.Add((new NotificationCreatedEvent(userId, n.ToDto(), DateTimeOffset.UtcNow), [RealtimeContract.UserGroup(userId)]));
    }

    public void NotifyManagers(NotificationType type, string title, string message, Guid? requestId)
    {
        foreach (var m in store.Users.Where(u => u.Role is UserRole.Manager && u.IsActive))
            NotifyUser(m.Id, type, title, message, requestId);
    }

    public void NotifyTenant(MaintenanceRequest r, NotificationType type, string title, string message)
    {
        var tenant = store.Tenants.First(t => t.Id == r.TenantId);
        NotifyUser(tenant.UserId, type, title, message, r.Id);
    }

    public void Raise(RealtimeEvent evt, params string[] groups) { lock (_pending) _pending.Add((evt, groups)); }

    public async Task FlushAsync()
    {
        (RealtimeEvent, string[])[] items;
        lock (_pending) { items = _pending.ToArray(); _pending.Clear(); }
        foreach (var (evt, groups) in items) await notifier.PublishAsync(evt, groups);
    }
}

public sealed class DemoMaintenanceRequestService(DemoDataStore store, ICurrentUserContext current, DemoOptions options, IRealtimeNotifier notifier)
    : DemoServiceBase(store, current, options), IMaintenanceRequestService
{
    private readonly DemoWorkflowEvents _events = new(store, notifier);

    public async Task<PagedResult<MaintenanceRequestSummaryDto>> QueryAsync(MaintenanceQuery q, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() =>
        {
            IEnumerable<MaintenanceRequest> src = VisibleRequests();
            if (q.Status is { } st) src = src.Where(r => r.Status == st);
            if (q.Priority is { } pr) src = src.Where(r => r.Priority == pr);
            if (q.Category is { } cat) src = src.Where(r => r.Category == cat);
            if (q.PropertyId is { } pid) src = src.Where(r => r.PropertyId == pid);
            if (q.TenantId is { } tid) src = src.Where(r => r.TenantId == tid);
            if (q.OpenOnly) src = src.Where(r => r.IsOpen);
            var items = src.Select(r => r.ToSummary(Store));
            if (q.WorkerId is { } wid) items = items.Where(r => r.AssignedWorkerId == wid);
            if (!string.IsNullOrWhiteSpace(q.Search))
            {
                var s = q.Search.Trim();
                items = items.Where(r => r.Title.Contains(s, StringComparison.OrdinalIgnoreCase) || r.ReferenceNumber.Contains(s, StringComparison.OrdinalIgnoreCase)
                    || r.TenantName.Contains(s, StringComparison.OrdinalIgnoreCase) || r.PropertyName.Contains(s, StringComparison.OrdinalIgnoreCase)
                    || r.UnitNumber.Equals(s, StringComparison.OrdinalIgnoreCase));
            }
            items = q.SortBy switch
            {
                "oldest" => items.OrderBy(r => r.CreatedAt),
                "priority" => items.OrderByDescending(r => r.Priority).ThenByDescending(r => r.CreatedAt),
                "updated" => items.OrderByDescending(r => r.UpdatedAt),
                _ => items.OrderByDescending(r => r.CreatedAt)
            };
            var list = items.ToList();
            var page = Math.Max(1, q.Page);
            var size = Math.Clamp(q.PageSize, 1, 200);
            return new PagedResult<MaintenanceRequestSummaryDto>(list.Skip((page - 1) * size).Take(size).ToList(), list.Count, page, size);
        });
    }

    public async Task<MaintenanceRequestDetailDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() => Get(id).ToDetail(Store, Me.Role));
    }

    public async Task<MaintenanceRequestDetailDto> CreateAsync(CreateMaintenanceRequest request, CancellationToken ct = default)
    {
        if (Me.Role != UserRole.Tenant) throw new ForbiddenException("Only tenants can submit maintenance requests from the app.");
        ModelValidator.EnsureValid(request);
        ValidatePhotos(request.Photos);
        await LatencyAsync(ct);
        var dto = Locked(() =>
        {
            var tenant = Store.TenantByUser(Me.Id) ?? throw new NotFoundException("Tenant profile", Me.Id);
            var tenancy = Store.ActiveTenancy(tenant.Id) ?? throw new RentCareException("You need an active tenancy to report a repair.", "no_tenancy", 409);
            var unit = Store.Units.First(u => u.Id == tenancy.UnitId);
            var property = Store.Properties.First(p => p.Id == unit.PropertyId);
            var r = new MaintenanceRequest
            {
                ReferenceNumber = Store.NextReference(), Title = request.Title.Trim(), Description = request.Description.Trim(),
                Category = request.Category!.Value, Priority = request.Priority, PropertyId = property.Id, UnitId = unit.Id, TenantId = tenant.Id,
                PreferredVisitDate = request.PreferredVisitDate, PreferredTimeWindow = request.PreferredTimeWindow,
                AccessInstructions = request.AccessInstructions, PermissionToEnter = request.PermissionToEnter, UpdatedAt = DateTimeOffset.UtcNow
            };
            r.StatusHistory.Add(new RequestStatusHistory { MaintenanceRequestId = r.Id, ToStatus = RequestStatus.Submitted, ChangedByUserId = Me.Id, Note = "Request submitted from the RentCare app." });
            Store.Requests.Add(r);
            AddAttachments(r, null, AttachmentKind.IssuePhoto, request.Photos);
            Store.Audit(Me.Id, "request.create", nameof(MaintenanceRequest), r.Id, r.ReferenceNumber);

            var urgency = r.Priority >= Priority.High ? $"{r.Priority} priority request" : "New maintenance request";
            _events.NotifyManagers(NotificationType.RequestSubmitted, urgency, $"{r.ReferenceNumber} · {r.Title} — {property.Name} {unit.UnitNumber}", r.Id);
            _events.NotifyTenant(r, NotificationType.StatusChanged, "Request received", $"{r.ReferenceNumber} · We've received your request and will review it shortly.");
            _events.Raise(new RequestCreatedEvent(r.Id, r.ReferenceNumber, r.Title, r.Priority, r.PropertyId, DateTimeOffset.UtcNow),
                RealtimeContract.RoleGroup(UserRole.Manager), RealtimeContract.RoleGroup(UserRole.Admin));
            return r.ToDetail(Store, Me.Role);
        });
        await _events.FlushAsync();
        return dto;
    }

    public Task<MaintenanceRequestDetailDto> StartReviewAsync(Guid id, CancellationToken ct = default) => StaffTransition(id, ct, r =>
    {
        r.ChangeStatus(RequestStatus.UnderReview, Me.Id, "Manager is reviewing the request.");
        _events.NotifyTenant(r, NotificationType.StatusChanged, "Request under review", $"{r.ReferenceNumber} · Your property manager is reviewing the request.");
    });

    public async Task<MaintenanceRequestDetailDto> AssignAsync(Guid id, AssignWorkerRequest request, CancellationToken ct = default)
    {
        ModelValidator.EnsureValid(request);
        return await StaffTransition(id, ct, r =>
        {
            var worker = Store.Workers.FirstOrDefault(w => w.Id == request.WorkerId) ?? throw new NotFoundException("Worker", request.WorkerId!);
            var workerUser = Store.UserById(worker.UserId);
            if (worker.Availability == WorkerAvailability.OffDuty)
                throw new RentCareException($"{workerUser.FullName} is off duty. Choose another worker or change their availability.", "worker_unavailable", 409);

            var previous = Store.WorkOrderFor(r.Id);
            if (previous is { IsActive: true })
            {
                previous.Status = WorkOrderStatus.Cancelled;
                var prevUser = Store.Workers.First(w => w.Id == previous.WorkerId).UserId;
                if (prevUser != worker.UserId)
                    _events.NotifyUser(prevUser, NotificationType.StatusChanged, "Job reassigned", $"{r.ReferenceNumber} · {r.Title} has been reassigned.", r.Id);
            }

            r.ChangeStatus(RequestStatus.Assigned, Me.Id, $"Assigned to {workerUser.FullName}.");
            var wo = new WorkOrder
            {
                MaintenanceRequestId = r.Id, MaintenanceRequest = r, WorkerId = worker.Id, Worker = worker, Status = WorkOrderStatus.Pending,
                ScheduledFor = request.ScheduledFor, EstimatedHours = request.EstimatedHours, ManagerInstructions = request.Instructions
            };
            wo.Updates.Add(new WorkUpdate { WorkOrderId = wo.Id, AuthorUserId = Me.Id, Type = WorkUpdateType.StatusChange, Message = "Work order created and assigned.", NewStatus = WorkOrderStatus.Pending });
            Store.WorkOrders.Add(wo);
            r.WorkOrder = wo;

            var when = wo.ScheduledFor is { } s ? $" Visit planned for {s.LocalDateTime:ddd d MMM, HH:mm}." : "";
            _events.NotifyUser(worker.UserId, NotificationType.WorkerAssigned, r.Priority == Priority.Emergency ? "Emergency job assigned" : "New job assigned",
                $"{r.ReferenceNumber} · {r.Title}.{when}", r.Id);
            _events.NotifyTenant(r, NotificationType.WorkerAssigned, "Technician assigned", $"{r.ReferenceNumber} · {workerUser.FullName} has been assigned to your request.{when}");
            _events.Raise(new WorkerAssignedEvent(r.Id, wo.Id, worker.Id, worker.UserId, r.ReferenceNumber, wo.ScheduledFor, DateTimeOffset.UtcNow),
                RealtimeContract.UserGroup(worker.UserId), RealtimeContract.RoleGroup(UserRole.Manager));
        });
    }

    public Task<MaintenanceRequestDetailDto> UpdatePriorityAsync(Guid id, Priority priority, CancellationToken ct = default) => StaffTransition(id, ct, r =>
    {
        if (r.Priority == priority) return;
        var old = r.Priority;
        r.Priority = priority;
        r.Touch();
        r.Notes.Add(new RequestNote { MaintenanceRequestId = r.Id, AuthorUserId = Me.Id, Body = $"Priority changed from {old} to {priority}.", IsInternal = true });
    }, publishStatus: false);

    public Task<MaintenanceRequestDetailDto> ApproveAsync(Guid id, string? note, CancellationToken ct = default) => StaffTransition(id, ct, r =>
    {
        r.ChangeStatus(RequestStatus.Approved, Me.Id, string.IsNullOrWhiteSpace(note) ? "Work inspected and approved." : note);
        if (Store.WorkOrderFor(r.Id) is { } wo)
        {
            wo.Status = WorkOrderStatus.Closed;
            var workerUser = Store.Workers.First(w => w.Id == wo.WorkerId).UserId;
            _events.NotifyUser(workerUser, NotificationType.RequestApproved, "Work approved", $"{r.ReferenceNumber} · {r.Title} was approved by the manager.", r.Id);
        }
        _events.NotifyTenant(r, NotificationType.RequestApproved, "Repair completed", $"{r.ReferenceNumber} · {r.Title} has been completed and signed off.");
    });

    public Task<MaintenanceRequestDetailDto> RejectAsync(Guid id, string reason, CancellationToken ct = default)
    {
        RequireReason(reason);
        return StaffTransition(id, ct, r =>
        {
            r.ChangeStatus(RequestStatus.Rejected, Me.Id, reason.Trim());
            _events.NotifyTenant(r, NotificationType.StatusChanged, "Request declined", $"{r.ReferenceNumber} · {reason.Trim()}");
        });
    }

    public Task<MaintenanceRequestDetailDto> ReopenAsync(Guid id, string reason, CancellationToken ct = default)
    {
        RequireReason(reason);
        return StaffTransition(id, ct, r =>
        {
            r.ChangeStatus(RequestStatus.Reopened, Me.Id, reason.Trim());
            if (Store.WorkOrderFor(r.Id) is { } wo)
            {
                wo.Status = WorkOrderStatus.Closed;
                var workerUser = Store.Workers.First(w => w.Id == wo.WorkerId).UserId;
                _events.NotifyUser(workerUser, NotificationType.RequestReopened, "Job reopened", $"{r.ReferenceNumber} · {reason.Trim()}", r.Id);
            }
            _events.NotifyTenant(r, NotificationType.RequestReopened, "Request reopened", $"{r.ReferenceNumber} · Your request has been reopened for further work.");
        });
    }

    public async Task<MaintenanceRequestDetailDto> AddNoteAsync(Guid id, AddNoteRequest request, CancellationToken ct = default)
    {
        ModelValidator.EnsureValid(request);
        await LatencyAsync(ct);
        var dto = Locked(() =>
        {
            var r = Get(id);
            var isInternal = IsStaff && request.IsInternal;
            r.Notes.Add(new RequestNote { MaintenanceRequestId = r.Id, AuthorUserId = Me.Id, Body = request.Body.Trim(), IsInternal = isInternal });
            r.Touch();
            if (!isInternal && Me.Role == UserRole.Tenant)
                _events.NotifyManagers(NotificationType.StatusChanged, "Tenant added a comment", $"{r.ReferenceNumber} · {Trunc(request.Body)}", r.Id);
            else if (!isInternal && IsStaff)
                _events.NotifyTenant(r, NotificationType.StatusChanged, "New message on your request", $"{r.ReferenceNumber} · {Trunc(request.Body)}");
            return r.ToDetail(Store, Me.Role);
        });
        await _events.FlushAsync();
        return dto;
    }

    public async Task<MaintenanceRequestDetailDto> AddPhotosAsync(Guid id, IReadOnlyList<UploadFile> photos, CancellationToken ct = default)
    {
        ValidatePhotos(photos);
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var r = Get(id);
            if (Me.Role == UserRole.Tenant && !r.IsOpen) throw new RentCareException("Photos can only be added to open requests.", "request_closed", 409);
            AddAttachments(r, null, AttachmentKind.IssuePhoto, photos);
            r.Touch();
            return r.ToDetail(Store, Me.Role);
        });
    }

    public async Task<MaintenanceRequestDetailDto> CancelAsync(Guid id, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        var dto = Locked(() =>
        {
            var r = Get(id);
            if (Me.Role != UserRole.Tenant || r.Status is not (RequestStatus.Submitted or RequestStatus.UnderReview))
                throw new RentCareException("Only requests that have not been assigned yet can be withdrawn.", "cannot_cancel", 409);
            r.ChangeStatus(RequestStatus.Rejected, Me.Id, "Withdrawn by the tenant.");
            _events.NotifyManagers(NotificationType.StatusChanged, "Request withdrawn", $"{r.ReferenceNumber} · {r.Title} was withdrawn by the tenant.", r.Id);
            return r.ToDetail(Store, Me.Role);
        });
        await _events.FlushAsync();
        return dto;
    }

    // ───────────── helpers ─────────────
    private IEnumerable<MaintenanceRequest> VisibleRequests()
    {
        switch (Me.Role)
        {
            case UserRole.Manager or UserRole.Admin:
                return Store.Requests;
            case UserRole.Tenant:
                var tenant = Store.TenantByUser(Me.Id);
                return tenant is null ? [] : Store.Requests.Where(r => r.TenantId == tenant.Id);
            default:
                var worker = Store.WorkerByUser(Me.Id);
                if (worker is null) return [];
                var ids = Store.WorkOrders.Where(w => w.WorkerId == worker.Id).Select(w => w.MaintenanceRequestId).ToHashSet();
                return Store.Requests.Where(r => ids.Contains(r.Id));
        }
    }

    private MaintenanceRequest Get(Guid id) =>
        VisibleRequests().FirstOrDefault(r => r.Id == id) ?? throw new NotFoundException("Maintenance request", id);

    private async Task<MaintenanceRequestDetailDto> StaffTransition(Guid id, CancellationToken ct, Action<MaintenanceRequest> apply, bool publishStatus = true)
    {
        RequireStaff();
        await LatencyAsync(ct);
        var dto = Locked(() =>
        {
            var r = Get(id);
            apply(r);
            Store.Audit(Me.Id, "request.update", nameof(MaintenanceRequest), r.Id, r.Status.ToString());
            if (publishStatus)
            {
                var tenantUser = Store.Tenants.First(t => t.Id == r.TenantId).UserId;
                var wo = Store.WorkOrderFor(r.Id);
                var groups = new List<string> { RealtimeContract.UserGroup(tenantUser), RealtimeContract.RoleGroup(UserRole.Manager) };
                if (wo is not null) groups.Add(RealtimeContract.UserGroup(Store.Workers.First(w => w.Id == wo.WorkerId).UserId));
                _events.Raise(new WorkOrderStatusChangedEvent(r.Id, wo?.Id, r.Status, r.ReferenceNumber, DateTimeOffset.UtcNow), groups.ToArray());
            }
            return r.ToDetail(Store, Me.Role);
        });
        await _events.FlushAsync();
        return dto;
    }

    internal static void ValidatePhotos(IReadOnlyCollection<UploadFile> photos)
    {
        if (photos.Count > 6) throw new ValidationFailedException(new Dictionary<string, string[]> { ["Photos"] = ["You can attach up to 6 photos."] });
        foreach (var p in photos)
        {
            if (p.Size > UploadFile.MaxPhotoBytes)
                throw new ValidationFailedException(new Dictionary<string, string[]> { ["Photos"] = [$"{p.FileName} is larger than 10 MB."] });
            if (!UploadFile.AllowedImageTypes.Contains(p.ContentType, StringComparer.OrdinalIgnoreCase))
                throw new ValidationFailedException(new Dictionary<string, string[]> { ["Photos"] = [$"{p.FileName} is not a supported image (JPEG, PNG, WebP or HEIC)."] });
        }
    }

    internal static void AddAttachments(DemoDataStore store, Guid userId, MaintenanceRequest r, Guid? workOrderId, AttachmentKind kind, IEnumerable<UploadFile> files)
    {
        foreach (var f in files)
        {
            var id = Guid.NewGuid();
            store.Attachments.Add(new RequestAttachment
            {
                Id = id, MaintenanceRequestId = r.Id, WorkOrderId = workOrderId, Kind = kind, FileName = f.FileName, ContentType = f.ContentType,
                SizeBytes = f.Size, StoragePath = $"requests/{r.Id}/{id}{Path.GetExtension(f.FileName)}",
                // Demo only: the image is kept in memory as a data URL. Production uploads to Supabase Storage.
                Url = $"data:{f.ContentType};base64,{Convert.ToBase64String(f.Content)}", UploadedByUserId = userId
            });
        }
    }

    private void AddAttachments(MaintenanceRequest r, Guid? workOrderId, AttachmentKind kind, IEnumerable<UploadFile> files) =>
        AddAttachments(Store, Me.Id, r, workOrderId, kind, files);

    private static void RequireReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5)
            throw new ValidationFailedException(new Dictionary<string, string[]> { ["Reason"] = ["Please give a reason (at least 5 characters)."] });
    }

    private static string Trunc(string s) => s.Length <= 80 ? s : s[..78] + "…";
}

public sealed class DemoWorkOrderService(DemoDataStore store, ICurrentUserContext current, DemoOptions options, IRealtimeNotifier notifier)
    : DemoServiceBase(store, current, options), IWorkOrderService
{
    private readonly DemoWorkflowEvents _events = new(store, notifier);

    public async Task<IReadOnlyList<WorkOrderDto>> GetMyJobsAsync(bool includeClosed = false, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var me = MyWorker();
            return Store.WorkOrders.Where(o => o.WorkerId == me.Id && (includeClosed || o.IsActive || o.Status == WorkOrderStatus.Completed))
                .Where(o => o.Status != WorkOrderStatus.Cancelled)
                .OrderBy(o => o.IsActive ? 0 : 1).ThenBy(o => o.ScheduledFor ?? DateTimeOffset.MaxValue).ThenByDescending(o => o.CreatedAt)
                .Select(o => o.ToDto(Store)).ToList();
        });
    }

    public async Task<IReadOnlyList<WorkOrderDto>> GetAllAsync(WorkOrderStatus? status = null, CancellationToken ct = default)
    {
        RequireStaff();
        await LatencyAsync(ct);
        return Locked(() => Store.WorkOrders.Where(o => status is null || o.Status == status)
            .OrderByDescending(o => o.CreatedAt).Select(o => o.ToDto(Store)).ToList());
    }

    public async Task<WorkOrderDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() => Get(id).ToDto(Store));
    }

    public Task<WorkOrderDto> AcceptAsync(Guid id, CancellationToken ct = default) => WorkerAction(id, ct, (wo, r) =>
    {
        if (wo.Status != WorkOrderStatus.Pending) throw new RentCareException("Only jobs awaiting acceptance can be accepted.", "invalid_transition", 409);
        r.ChangeStatus(RequestStatus.Accepted, Me.Id, "Job accepted.");
        wo.Status = WorkOrderStatus.Accepted; wo.AcceptedAt = DateTimeOffset.UtcNow;
        AddUpdate(wo, WorkUpdateType.StatusChange, "Accepted the job.", WorkOrderStatus.Accepted);
        var when = wo.ScheduledFor is { } s ? $" Visit planned for {s.LocalDateTime:ddd d MMM, HH:mm}." : "";
        _events.NotifyTenant(r, NotificationType.StatusChanged, "Technician confirmed", $"{r.ReferenceNumber} · {Me.FullName} accepted the job.{when}");
        _events.NotifyManagers(NotificationType.StatusChanged, "Job accepted", $"{r.ReferenceNumber} · accepted by {Me.FullName}.", r.Id);
    });

    public async Task<WorkOrderDto> DeclineAsync(Guid id, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5)
            throw new ValidationFailedException(new Dictionary<string, string[]> { ["Reason"] = ["Please give a reason (at least 5 characters)."] });
        return await WorkerAction(id, ct, (wo, r) =>
        {
            if (wo.Status is not (WorkOrderStatus.Pending or WorkOrderStatus.Accepted))
                throw new RentCareException("This job can no longer be declined.", "invalid_transition", 409);
            r.ChangeStatus(RequestStatus.UnderReview, Me.Id, $"Declined by {Me.FullName}: {reason.Trim()}");
            wo.Status = WorkOrderStatus.Declined;
            AddUpdate(wo, WorkUpdateType.StatusChange, $"Declined: {reason.Trim()}", WorkOrderStatus.Declined);
            _events.NotifyManagers(NotificationType.StatusChanged, "Job declined — reassign", $"{r.ReferenceNumber} · {Me.FullName}: {reason.Trim()}", r.Id);
        });
    }

    public Task<WorkOrderDto> StartAsync(Guid id, CancellationToken ct = default) => WorkerAction(id, ct, (wo, r) =>
    {
        if (wo.Status != WorkOrderStatus.Accepted) throw new RentCareException("Accept the job before starting work.", "invalid_transition", 409);
        r.ChangeStatus(RequestStatus.InProgress, Me.Id, "Work started on site.");
        wo.Status = WorkOrderStatus.InProgress; wo.StartedAt = DateTimeOffset.UtcNow;
        AddUpdate(wo, WorkUpdateType.StatusChange, "Arrived on site and started work.", WorkOrderStatus.InProgress);
        _events.NotifyTenant(r, NotificationType.StatusChanged, "Repair in progress", $"{r.ReferenceNumber} · {Me.FullName} has started work.");
    });

    public async Task<WorkOrderDto> ScheduleAsync(Guid id, ScheduleVisitRequest request, CancellationToken ct = default)
    {
        ModelValidator.EnsureValid(request);
        var when = request.ToDateTimeOffset()!.Value;
        if (when < DateTimeOffset.Now.AddMinutes(-5))
            throw new ValidationFailedException(new Dictionary<string, string[]> { [nameof(request.Date)] = ["Choose a time in the future."] });
        return await WorkerAction(id, ct, (wo, r) =>
        {
            if (!wo.IsActive) throw new RentCareException("Only active jobs can be scheduled.", "invalid_transition", 409);
            wo.ScheduledFor = when;
            AddUpdate(wo, WorkUpdateType.Schedule, $"Visit scheduled for {when.LocalDateTime:ddd d MMM, HH:mm}." + (string.IsNullOrWhiteSpace(request.Note) ? "" : $" {request.Note}"), null);
            _events.NotifyTenant(r, NotificationType.StatusChanged, "Visit scheduled", $"{r.ReferenceNumber} · {Me.FullName} will visit on {when.LocalDateTime:ddd d MMM 'at' HH:mm}.");
        }, publish: false, allowStaff: true);
    }

    public Task<WorkOrderDto> AddUpdateAsync(Guid id, string message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message) || message.Trim().Length < 3)
            throw new ValidationFailedException(new Dictionary<string, string[]> { ["Message"] = ["Write a short update (at least 3 characters)."] });
        return WorkerAction(id, ct, (wo, r) =>
        {
            if (wo.Status is WorkOrderStatus.Closed or WorkOrderStatus.Cancelled or WorkOrderStatus.Declined)
                throw new RentCareException("This job is closed.", "job_closed", 409);
            AddUpdate(wo, WorkUpdateType.Note, message.Trim(), null);
            r.Touch();
        }, publish: false);
    }

    public async Task<WorkOrderDto> UploadPhotosAsync(Guid id, AttachmentKind kind, IReadOnlyList<UploadFile> photos, CancellationToken ct = default)
    {
        if (kind is not (AttachmentKind.BeforePhoto or AttachmentKind.AfterPhoto))
            throw new ValidationFailedException(new Dictionary<string, string[]> { ["Kind"] = ["Choose before or after photos."] });
        if (photos.Count == 0)
            throw new ValidationFailedException(new Dictionary<string, string[]> { ["Photos"] = ["Choose at least one photo."] });
        DemoMaintenanceRequestService.ValidatePhotos(photos);
        return await WorkerAction(id, ct, (wo, r) =>
        {
            if (wo.Status is not (WorkOrderStatus.Accepted or WorkOrderStatus.InProgress or WorkOrderStatus.Completed))
                throw new RentCareException("Accept the job before uploading photos.", "invalid_transition", 409);
            DemoMaintenanceRequestService.AddAttachments(Store, Me.Id, r, wo.Id, kind, photos);
            AddUpdate(wo, WorkUpdateType.Photo, $"Uploaded {photos.Count} {(kind == AttachmentKind.BeforePhoto ? "before" : "after")} photo{(photos.Count == 1 ? "" : "s")}.", null);
        }, publish: false);
    }

    public async Task<WorkOrderDto> CompleteAsync(Guid id, CompleteWorkRequest request, CancellationToken ct = default)
    {
        ModelValidator.EnsureValid(request);
        return await WorkerAction(id, ct, (wo, r) =>
        {
            if (wo.Status != WorkOrderStatus.InProgress) throw new RentCareException("Start the job before marking it complete.", "invalid_transition", 409);
            if (!Store.Attachments.Any(a => a.WorkOrderId == wo.Id && a.Kind == AttachmentKind.AfterPhoto))
                throw new RentCareException("Upload at least one after photo before completing the job.", "after_photo_required", 422);
            r.ChangeStatus(RequestStatus.Completed, Me.Id, request.Summary.Trim());
            wo.Status = WorkOrderStatus.Completed; wo.CompletedAt = DateTimeOffset.UtcNow;
            wo.CompletionSummary = request.Summary.Trim(); wo.ActualHours = request.ActualHours;
            AddUpdate(wo, WorkUpdateType.StatusChange, "Marked the job as completed.", WorkOrderStatus.Completed);
            _events.NotifyManagers(NotificationType.RepairCompleted, "Repair awaiting approval", $"{r.ReferenceNumber} · {r.Title} was marked complete by {Me.FullName}.", r.Id);
            _events.NotifyTenant(r, NotificationType.RepairCompleted, "Repair finished", $"{r.ReferenceNumber} · The technician has finished. Your manager will confirm shortly.");
            _events.Raise(new RepairCompletedEvent(r.Id, wo.Id, r.ReferenceNumber, DateTimeOffset.UtcNow), RealtimeContract.RoleGroup(UserRole.Manager));
        });
    }

    public async Task<IReadOnlyList<ScheduleItemDto>> GetScheduleAsync(DateOnly from, DateOnly to, Guid? workerId = null, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() =>
        {
            Guid? filter = IsStaff ? workerId : MyWorker().Id;
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue));
            var end = new DateTimeOffset(to.ToDateTime(TimeOnly.MaxValue));
            return Store.WorkOrders
                .Where(o => o.ScheduledFor is { } s && s >= start && s <= end && o.Status is not (WorkOrderStatus.Cancelled or WorkOrderStatus.Declined))
                .Where(o => filter is null || o.WorkerId == filter)
                .OrderBy(o => o.ScheduledFor)
                .Select(o =>
                {
                    var r = Store.Requests.First(x => x.Id == o.MaintenanceRequestId);
                    var w = Store.Workers.First(x => x.Id == o.WorkerId);
                    return new ScheduleItemDto(o.Id, r.Id, r.ReferenceNumber, r.Title, w.Id, Store.UserById(w.UserId).FullName,
                        Store.Properties.First(p => p.Id == r.PropertyId).Name, Store.Units.First(u => u.Id == r.UnitId).UnitNumber,
                        o.ScheduledFor!.Value, o.EstimatedHours, r.Priority, o.Status);
                }).ToList();
        });
    }

    // ───────────── helpers ─────────────
    private Worker MyWorker() =>
        Me.Role == UserRole.Worker ? Store.WorkerByUser(Me.Id) ?? throw new NotFoundException("Worker profile", Me.Id) : throw new ForbiddenException("Only maintenance workers have assigned jobs.");

    /// <summary>Workers may only access their own work orders; managers may access all.</summary>
    private WorkOrder Get(Guid id)
    {
        var wo = Store.WorkOrders.FirstOrDefault(o => o.Id == id) ?? throw new NotFoundException("Work order", id);
        if (IsStaff) return wo;
        if (Me.Role == UserRole.Worker && wo.WorkerId == MyWorker().Id) return wo;
        throw new NotFoundException("Work order", id); // do not reveal that the job exists
    }

    private void AddUpdate(WorkOrder wo, WorkUpdateType type, string message, WorkOrderStatus? status)
    {
        wo.Updates.Add(new WorkUpdate { WorkOrderId = wo.Id, AuthorUserId = Me.Id, Type = type, Message = message, NewStatus = status });
        wo.Touch();
    }

    private async Task<WorkOrderDto> WorkerAction(Guid id, CancellationToken ct, Action<WorkOrder, MaintenanceRequest> apply, bool publish = true, bool allowStaff = false)
    {
        if (Me.Role != UserRole.Worker && !(allowStaff && IsStaff))
            throw new ForbiddenException("Only the assigned worker can update this job.");
        await LatencyAsync(ct);
        var dto = Locked(() =>
        {
            var wo = Get(id);
            var r = Store.Requests.First(x => x.Id == wo.MaintenanceRequestId);
            apply(wo, r);
            Store.Audit(Me.Id, "workorder.update", nameof(WorkOrder), wo.Id, wo.Status.ToString());
            if (publish)
            {
                var tenantUser = Store.Tenants.First(t => t.Id == r.TenantId).UserId;
                _events.Raise(new WorkOrderStatusChangedEvent(r.Id, wo.Id, r.Status, r.ReferenceNumber, DateTimeOffset.UtcNow),
                    RealtimeContract.UserGroup(tenantUser), RealtimeContract.RoleGroup(UserRole.Manager), RealtimeContract.UserGroup(Me.Id));
            }
            return wo.ToDto(Store);
        });
        await _events.FlushAsync();
        return dto;
    }
}
