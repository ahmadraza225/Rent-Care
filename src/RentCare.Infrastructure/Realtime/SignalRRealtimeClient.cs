using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using RentCare.Application.Interfaces;
using RentCare.Infrastructure.Http;

namespace RentCare.Infrastructure.Realtime;

/// <summary>
/// SignalR client for RentCare.Api's MaintenanceHub. Used when RentCare:DataMode = "Api".
/// The server puts each connection in groups user:{id} and role:{role} based on the JWT.
/// </summary>
public sealed class SignalRRealtimeClient(string apiBaseUrl, ApiSessionStore sessions) : IRealtimeClient, IAsyncDisposable
{
    private HubConnection? _connection;

    public bool IsConnected => _connection?.State == HubConnectionState.Connected;
    public string ConnectionMode => "SignalR · " + (_connection?.State.ToString() ?? "Disconnected");
    public event Action<RealtimeEvent>? EventReceived;

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        if (_connection is not null) await DisconnectAsync(ct);
        _connection = new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri(apiBaseUrl), RealtimeContract.HubPath.TrimStart('/')), o =>
                o.AccessTokenProvider = () => Task.FromResult(sessions.Session?.AccessToken))
            .WithAutomaticReconnect([TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)])
            .AddJsonProtocol(o => RentCareJson.Configure(o.PayloadSerializerOptions))
            .Build();

        _connection.On<RequestCreatedEvent>(RealtimeContract.RequestCreated, e => EventReceived?.Invoke(e));
        _connection.On<WorkerAssignedEvent>(RealtimeContract.WorkerAssigned, e => EventReceived?.Invoke(e));
        _connection.On<WorkOrderStatusChangedEvent>(RealtimeContract.WorkOrderStatusChanged, e => EventReceived?.Invoke(e));
        _connection.On<RepairCompletedEvent>(RealtimeContract.RepairCompleted, e => EventReceived?.Invoke(e));
        _connection.On<NotificationCreatedEvent>(RealtimeContract.NotificationCreated, e => EventReceived?.Invoke(e));

        try { await _connection.StartAsync(ct); }
        catch (Exception) { /* offline: automatic reconnect is not active until first successful start; UI shows ConnectionMode */ }
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        if (_connection is null) return;
        await _connection.DisposeAsync();
        _connection = null;
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
