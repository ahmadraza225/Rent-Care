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
        var connection = _connection = new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri(apiBaseUrl), RealtimeContract.HubPath.TrimStart('/')), o =>
                o.AccessTokenProvider = () => sessions.FreshToken?.Invoke() ?? Task.FromResult(sessions.Session?.AccessToken))
            .WithAutomaticReconnect(new KeepTrying())
            .AddJsonProtocol(o => RentCareJson.Configure(o.PayloadSerializerOptions))
            .Build();

        _connection.On<RequestCreatedEvent>(RealtimeContract.RequestCreated, e => EventReceived?.Invoke(e));
        _connection.On<WorkerAssignedEvent>(RealtimeContract.WorkerAssigned, e => EventReceived?.Invoke(e));
        _connection.On<WorkOrderStatusChangedEvent>(RealtimeContract.WorkOrderStatusChanged, e => EventReceived?.Invoke(e));
        _connection.On<RepairCompletedEvent>(RealtimeContract.RepairCompleted, e => EventReceived?.Invoke(e));
        _connection.On<NotificationCreatedEvent>(RealtimeContract.NotificationCreated, e => EventReceived?.Invoke(e));

        connection.Reconnected += _ => { EventReceived?.Invoke(new ConnectionRestoredEvent(DateTimeOffset.UtcNow)); return Task.CompletedTask; };
        _ = StartAsync(connection); // pages do not wait for live updates
    }

    /// <summary>Automatic reconnect only works after the first successful start, so that one is repeated here.</summary>
    private async Task StartAsync(HubConnection connection)
    {
        for (var attempt = 1; ReferenceEquals(connection, _connection) && sessions.Session is not null; attempt++)
        {
            try
            {
                await connection.StartAsync();
                if (attempt > 1) EventReceived?.Invoke(new ConnectionRestoredEvent(DateTimeOffset.UtcNow));
                return;
            }
            catch (ObjectDisposedException) { return; }
            catch (Exception) { await Task.Delay(KeepTrying.Delay(attempt)); }
        }
    }

    private sealed class KeepTrying : IRetryPolicy
    {
        public static TimeSpan Delay(long attempt) => TimeSpan.FromSeconds(Math.Min(2 * attempt, 30));
        public TimeSpan? NextRetryDelay(RetryContext context) => Delay(context.PreviousRetryCount);
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        if (_connection is null) return;
        var old = _connection;
        _connection = null;
        await old.DisposeAsync();
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
