using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RentCare.Api.Auth;
using RentCare.Application.Interfaces;

namespace RentCare.Api.Realtime;

/// <summary>
/// Real-time hub at /hubs/maintenance. Clients only receive; the server pushes via <see cref="SignalRRealtimeNotifier"/>.
/// Each connection joins user:{id} and role:{role} groups derived from its JWT.
/// </summary>
[Authorize]
public sealed class MaintenanceHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        var userId = Context.User?.FindFirst(RentCareClaims.Subject)?.Value ?? Context.UserIdentifier;
        var role = Context.User?.FindFirst(RentCareClaims.Role)?.Value;
        if (Guid.TryParse(userId, out var id)) await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeContract.UserGroup(id));
        if (role is not null) await Groups.AddToGroupAsync(Context.ConnectionId, $"role:{role}");
        await base.OnConnectedAsync();
    }
}

public sealed class SignalRRealtimeNotifier(IHubContext<MaintenanceHub> hub, ILogger<SignalRRealtimeNotifier> logger) : IRealtimeNotifier
{
    public async Task PublishAsync(RealtimeEvent evt, IEnumerable<string> groups, CancellationToken ct = default)
    {
        var method = evt switch
        {
            RequestCreatedEvent => RealtimeContract.RequestCreated,
            WorkerAssignedEvent => RealtimeContract.WorkerAssigned,
            WorkOrderStatusChangedEvent => RealtimeContract.WorkOrderStatusChanged,
            RepairCompletedEvent => RealtimeContract.RepairCompleted,
            NotificationCreatedEvent => RealtimeContract.NotificationCreated,
            _ => throw new ArgumentOutOfRangeException(nameof(evt), evt.GetType().Name)
        };
        var targets = groups.Distinct().ToList();
        // Send the concrete type so the payload contains all properties
        await hub.Clients.Groups(targets).SendAsync(method, (object)evt, ct); // object → serialised with its runtime type
        logger.LogDebug("Realtime {Method} → {Groups}", method, string.Join(",", targets));
    }
}

/// <summary>The server has no "client" side; demo services that subscribe to events get this no-op.</summary>
public sealed class NullRealtimeClient : IRealtimeClient
{
    public bool IsConnected => false;
    public string ConnectionMode => "server";
    public event Action<RealtimeEvent>? EventReceived { add { } remove { } }
    public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
    public Task DisconnectAsync(CancellationToken ct = default) => Task.CompletedTask;
}
