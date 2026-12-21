using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;
using RentCare.Infrastructure.Demo;

namespace RentCare.Tests;

/// <summary>Switchable caller identity for service tests.</summary>
public sealed class TestUser : ICurrentUserContext
{
    public UserDto? User { get; set; }
}

public sealed class RecordingNotifier : IRealtimeNotifier
{
    public List<(RealtimeEvent Evt, string[] Groups)> Events { get; } = new();
    public Task PublishAsync(RealtimeEvent evt, IEnumerable<string> groups, CancellationToken ct = default)
    {
        Events.Add((evt, groups.ToArray()));
        return Task.CompletedTask;
    }
}

/// <summary>Builds the demo services wired together exactly as the client apps do (no latency).</summary>
public sealed class DemoHarness
{
    public DemoDataStore Store { get; } = new();
    public TestUser Caller { get; } = new();
    public RecordingNotifier Notifier { get; } = new();
    public DemoOptions Options { get; } = new() { LatencyMs = 0 };

    public DemoMaintenanceRequestService Requests => new(Store, Caller, Options, Notifier);
    public DemoWorkOrderService WorkOrders => new(Store, Caller, Options, Notifier);
    public DemoWorkerService Workers => new(Store, Caller, Options);
    public DemoTenantService Tenants => new(Store, Caller, Options);
    public DemoDashboardService Dashboard => new(Store, Caller, Options);

    public void SignInAs(string email)
    {
        var u = Store.Users.Single(x => x.Email == email);
        Caller.User = new UserDto(u.Id, u.Email, u.FullName, u.Phone, u.Role);
    }

    public void AsManager() => SignInAs(DemoDataStore.ManagerEmail);
    public void AsTenant() => SignInAs(DemoDataStore.TenantEmail);
    public void AsWorker() => SignInAs(DemoDataStore.WorkerEmail);

    public static UploadFile Photo(string name = "photo.jpg") => new(name, "image/jpeg", [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4]);

    public Guid JamesWorkerId => Store.Workers.Single(w => w.UserId == Store.Users.Single(u => u.Email == DemoDataStore.WorkerEmail).Id).Id;

    public static CreateMaintenanceRequest LeakRequest() => new()
    {
        Title = "Leaking pipe under bathroom sink",
        Description = "Water is dripping from the pipe joint under the basin and the cabinet is damp.",
        Category = MaintenanceCategory.Plumbing,
        Priority = Priority.High,
        PreferredVisitDate = DateOnly.FromDateTime(DateTime.Today.AddDays(1)),
        AccessInstructions = "Key with concierge",
        Photos = [Photo()]
    };
}
