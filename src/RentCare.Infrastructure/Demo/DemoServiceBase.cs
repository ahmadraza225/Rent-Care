using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Common;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.Demo;

public sealed class DemoOptions
{
    /// <summary>Artificial latency so loading states are visible in the demo. 0 in tests.</summary>
    public int LatencyMs { get; set; } = 250;
}

/// <summary>In-process event bus used in demo mode in place of SignalR.</summary>
public sealed class DemoEventBus
{
    public event Action<RealtimeEvent, IReadOnlyCollection<string>>? Published;
    public void Publish(RealtimeEvent evt, IReadOnlyCollection<string> groups) => Published?.Invoke(evt, groups);
}

public sealed class DemoRealtimeNotifier(DemoEventBus bus) : IRealtimeNotifier
{
    public Task PublishAsync(RealtimeEvent evt, IEnumerable<string> groups, CancellationToken ct = default)
    {
        bus.Publish(evt, groups.ToArray());
        return Task.CompletedTask;
    }
}

/// <summary>Client side of the demo bus: delivers events addressed to the signed-in user's groups.</summary>
public sealed class DemoRealtimeClient : IRealtimeClient, IDisposable
{
    private readonly DemoEventBus _bus;
    private readonly ICurrentUserContext _current;
    public DemoRealtimeClient(DemoEventBus bus, ICurrentUserContext current)
    {
        _bus = bus; _current = current;
        _bus.Published += OnPublished;
    }

    public bool IsConnected { get; private set; } = true;
    public string ConnectionMode => "Demo event bus (in-process)";
    public event Action<RealtimeEvent>? EventReceived;

    private void OnPublished(RealtimeEvent evt, IReadOnlyCollection<string> groups)
    {
        if (!IsConnected || _current.User is not { } me) return;
        if (groups.Contains(RealtimeContract.UserGroup(me.Id)) || groups.Contains(RealtimeContract.RoleGroup(me.Role)))
            EventReceived?.Invoke(evt);
    }

    public Task ConnectAsync(CancellationToken ct = default) { IsConnected = true; return Task.CompletedTask; }
    public Task DisconnectAsync(CancellationToken ct = default) { IsConnected = false; return Task.CompletedTask; }
    public void Dispose() => _bus.Published -= OnPublished;
}

public abstract class DemoServiceBase(DemoDataStore store, ICurrentUserContext current, DemoOptions options)
{
    protected DemoDataStore Store { get; } = store;

    protected UserDto Me => current.User ?? throw new UnauthenticatedException();

    protected bool IsStaff => Me.Role is UserRole.Manager or UserRole.Admin;

    protected Task LatencyAsync(CancellationToken ct) => options.LatencyMs > 0 ? Task.Delay(options.LatencyMs, ct) : Task.CompletedTask;

    protected T Locked<T>(Func<T> func)
    {
        lock (Store.Sync)
        {
            try { return func(); }
            catch (DomainException ex) { throw new RentCareException(ex.Message, ex.Code, 409); }
        }
    }

    protected void Locked(Action action) => Locked(() => { action(); return true; });

    protected void RequireStaff()
    {
        if (!IsStaff) throw new ForbiddenException("Only property managers can do this.");
    }

    protected void RequireRole(UserRole role)
    {
        if (Me.Role != role && !IsStaff) throw new ForbiddenException();
    }
}
