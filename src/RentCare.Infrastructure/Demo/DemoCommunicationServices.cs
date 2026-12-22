using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Entities;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.Demo;

public sealed class DemoNotificationService : DemoServiceBase, INotificationService, IDisposable
{
    private readonly IRealtimeClient _realtime;

    public DemoNotificationService(DemoDataStore store, ICurrentUserContext current, DemoOptions options, IRealtimeClient realtime)
        : base(store, current, options)
    {
        _realtime = realtime;
        _realtime.EventReceived += OnEvent;
    }

    public event Action? NotificationsChanged;

    private void OnEvent(RealtimeEvent evt) => NotificationsChanged?.Invoke();

    public async Task<IReadOnlyList<NotificationDto>> GetMineAsync(bool unreadOnly = false, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() => Store.Notifications.Where(n => n.UserId == Me.Id && (!unreadOnly || !n.IsRead))
            .OrderByDescending(n => n.CreatedAt).Take(100).Select(n => n.ToDto()).ToList());
    }

    public Task<int> GetUnreadCountAsync(CancellationToken ct = default) =>
        Task.FromResult(Locked(() => Store.Notifications.Count(n => n.UserId == Me.Id && !n.IsRead)));

    public Task MarkReadAsync(Guid id, CancellationToken ct = default)
    {
        Locked(() => Store.Notifications.FirstOrDefault(n => n.Id == id && n.UserId == Me.Id)?.MarkRead());
        NotificationsChanged?.Invoke();
        return Task.CompletedTask;
    }

    public Task MarkAllReadAsync(CancellationToken ct = default)
    {
        Locked(() => { foreach (var n in Store.Notifications.Where(n => n.UserId == Me.Id)) n.MarkRead(); });
        NotificationsChanged?.Invoke();
        return Task.CompletedTask;
    }

    public void Dispose() => _realtime.EventReceived -= OnEvent;
}

public sealed class DemoNoticeService(DemoDataStore store, ICurrentUserContext current, DemoOptions options, IRealtimeNotifier notifier)
    : DemoServiceBase(store, current, options), INoticeService
{
    public async Task<IReadOnlyList<NoticeDto>> GetAllAsync(Guid? propertyId = null, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() => Store.Notices.Where(n => propertyId is null || n.PropertyId == propertyId || n.PropertyId is null)
            .OrderByDescending(n => n.IsPinned).ThenByDescending(n => n.PublishedAt).Select(n => n.ToDto(Store)).ToList());
    }

    public async Task<IReadOnlyList<NoticeDto>> GetForMeAsync(CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() =>
        {
            Guid? propertyId = null;
            if (Me.Role == UserRole.Tenant && Store.TenantByUser(Me.Id) is { } t && Store.ActiveTenancy(t.Id) is { } tenancy)
                propertyId = Store.Units.First(u => u.Id == tenancy.UnitId).PropertyId;
            var now = DateTimeOffset.UtcNow;
            return Store.Notices.Where(n => (n.PropertyId is null || n.PropertyId == propertyId || IsStaff) && (n.ExpiresAt is null || n.ExpiresAt > now))
                .OrderByDescending(n => n.IsPinned).ThenByDescending(n => n.PublishedAt).Select(n => n.ToDto(Store)).ToList();
        });
    }

    public async Task<NoticeDto> CreateAsync(NoticeUpsertRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        ModelValidator.EnsureValid(request);
        await LatencyAsync(ct);
        var events = new DemoWorkflowEvents(Store, notifier);
        var dto = Locked(() =>
        {
            var n = new PropertyNotice { AuthorUserId = Me.Id, PublishedAt = DateTimeOffset.UtcNow };
            Apply(n, request);
            Store.Notices.Add(n);
            // Notify affected tenants
            var tenantUsers = Store.Tenants.Where(t => Store.ActiveTenancy(t.Id) is { } ten &&
                (n.PropertyId is null || Store.Units.First(u => u.Id == ten.UnitId).PropertyId == n.PropertyId)).Select(t => t.UserId);
            foreach (var uid in tenantUsers) events.NotifyUser(uid, NotificationType.Announcement, "New announcement", n.Title, null);
            Store.Audit(Me.Id, "notice.create", nameof(PropertyNotice), n.Id, n.Title);
            return n.ToDto(Store);
        });
        await events.FlushAsync();
        return dto;
    }

    public async Task<NoticeDto> UpdateAsync(Guid id, NoticeUpsertRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        ModelValidator.EnsureValid(request);
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var n = Store.Notices.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Announcement", id);
            Apply(n, request);
            n.Touch();
            return n.ToDto(Store);
        });
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        RequireStaff();
        await LatencyAsync(ct);
        Locked(() =>
        {
            var n = Store.Notices.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Announcement", id);
            Store.Notices.Remove(n);
            Store.Audit(Me.Id, "notice.delete", nameof(PropertyNotice), id, n.Title);
        });
    }

    private static void Apply(PropertyNotice n, NoticeUpsertRequest r)
    {
        n.PropertyId = r.PropertyId; n.Title = r.Title.Trim(); n.Body = r.Body.Trim(); n.Category = r.Category; n.IsPinned = r.IsPinned; n.ExpiresAt = r.ExpiresAt;
    }
}

public sealed class DemoDocumentService(DemoDataStore store, ICurrentUserContext current, DemoOptions options)
    : DemoServiceBase(store, current, options), IDocumentService
{
    public const long MaxDocumentBytes = 25 * 1024 * 1024;

    public async Task<IReadOnlyList<DocumentDto>> GetAllAsync(DocumentQuery? query = null, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        query ??= new DocumentQuery();
        return Locked(() =>
        {
            IEnumerable<Document> docs = Store.Documents;
            if (!IsStaff)
            {
                var allowed = Me.Role == UserRole.Tenant
                    ? new[] { DocumentVisibility.Tenants, DocumentVisibility.Everyone }
                    : new[] { DocumentVisibility.Workers, DocumentVisibility.Everyone };
                docs = docs.Where(d => allowed.Contains(d.Visibility));
                if (Me.Role == UserRole.Tenant)
                {
                    var tenant = Store.TenantByUser(Me.Id);
                    var tenancy = tenant is null ? null : Store.ActiveTenancy(tenant.Id);
                    var propertyId = tenancy is null ? (Guid?)null : Store.Units.First(u => u.Id == tenancy.UnitId).PropertyId;
                    docs = docs.Where(d => (d.PropertyId is null || d.PropertyId == propertyId) && (d.TenantId is null || d.TenantId == tenant?.Id));
                }
            }
            if (query.Category is { } c) docs = docs.Where(d => d.Category == c);
            if (query.PropertyId is { } p) docs = docs.Where(d => d.PropertyId == p);
            if (!string.IsNullOrWhiteSpace(query.Search)) docs = docs.Where(d => d.Title.Contains(query.Search, StringComparison.OrdinalIgnoreCase));
            return docs.OrderByDescending(d => d.CreatedAt).Select(d => d.ToDto(Store)).ToList();
        });
    }

    public async Task<DocumentDto> UploadAsync(DocumentUploadRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        ModelValidator.EnsureValid(request);
        var file = request.File!;
        if (file.Size > MaxDocumentBytes)
            throw new ValidationFailedException(new Dictionary<string, string[]> { ["File"] = ["Documents must be 25 MB or smaller."] });
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var d = new Document
            {
                Title = request.Title.Trim(), Category = request.Category, Visibility = request.Visibility, PropertyId = request.PropertyId,
                IsKnowledgeSource = request.IsKnowledgeSource, FileName = file.FileName, ContentType = file.ContentType, SizeBytes = file.Size, PendingContent = file.Content,
                StoragePath = $"documents/{Guid.NewGuid()}{Path.GetExtension(file.FileName)}", UploadedByUserId = Me.Id,
                // Demo: plain-text files become searchable immediately; PDFs need server-side text extraction (Ahmed).
                ExtractedText = file.ContentType.StartsWith("text/") ? System.Text.Encoding.UTF8.GetString(file.Content) : null
            };
            Store.Documents.Add(d);
            Store.Audit(Me.Id, "document.upload", nameof(Document), d.Id, d.Title);
            return d.ToDto(Store);
        });
    }

    public Task SetKnowledgeSourceAsync(Guid id, bool isKnowledgeSource, CancellationToken ct = default)
    {
        RequireStaff();
        Locked(() =>
        {
            var d = Store.Documents.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Document", id);
            d.IsKnowledgeSource = isKnowledgeSource;
            d.Touch();
        });
        return Task.CompletedTask;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        RequireStaff();
        await LatencyAsync(ct);
        Locked(() =>
        {
            var d = Store.Documents.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Document", id);
            Store.Documents.Remove(d);
            Store.Audit(Me.Id, "document.delete", nameof(Document), id, d.Title);
        });
    }
}
