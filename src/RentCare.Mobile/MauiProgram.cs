using Microsoft.Extensions.Logging;
using RentCare.Application.Interfaces;
using RentCare.Infrastructure;
using RentCare.Infrastructure.Offline;
using RentCare.Shared.Services;

namespace RentCare.Mobile;

public static class MauiProgram
{
    /// <summary>
    /// Switch to DataMode.Api and set ApiBaseUrl once RentCare.Api is deployed with Supabase (see docs/AHMED_BACKEND_HANDOFF.md).
    /// Android emulators reach the host machine at http://10.0.2.2:5180/.
    /// </summary>
    public static readonly RentCareClientOptions ClientOptions = new()
    {
        DataMode = DataMode.Demo,
        ApiBaseUrl = "https://localhost:7180/",
        DemoLatencyMs = 250
    };

    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>().ConfigureFonts(fonts => fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular"));
        builder.Services.AddMauiBlazorWebView();

        builder.Services.AddRentCareClient(ClientOptions);
        builder.Services.AddSingleton(new UiEnvironment { IsMobileApp = true, IsDemo = ClientOptions.DataMode == DataMode.Demo, HostName = ".NET MAUI Blazor Hybrid" });
        builder.Services.AddSingleton<ToastService>();

        // Device storage: session in SecureStorage, offline cache + outbox in SQLite
        builder.Services.AddSingleton<ISessionStore, SecureSessionStore>();
        builder.Services.AddSingleton<SessionPersistence>();
        builder.Services.AddScoped<SignInRouter>();
        builder.Services.AddSingleton<IOfflineStore>(_ => SqliteOfflineStore.ForFile(Path.Combine(FileSystem.AppDataDirectory, "rentcare-offline.db")));
        builder.Services.AddSingleton<OfflineSyncService>();
        builder.Services.AddSingleton<ISyncService>(sp => sp.GetRequiredService<OfflineSyncService>());
        builder.Services.AddSingleton<IOfflineNoteQueue, OfflineNoteQueue>();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif
        var app = builder.Build();
        // Restore the previous session before the first page renders
        Task.Run(() => app.Services.GetRequiredService<SessionPersistence>().InitializeAsync()).GetAwaiter().GetResult();
        return app;
    }
}

/// <summary>Session persistence using the platform keychain/keystore.</summary>
public sealed class SecureSessionStore : ISessionStore
{
    public bool Remember { get; set; } = true;
    public Task<string?> GetAsync(string key) => SecureStorage.Default.GetAsync(key);
    public Task SetAsync(string key, string value) => SecureStorage.Default.SetAsync(key, value);
    public Task RemoveAsync(string key) { SecureStorage.Default.Remove(key); return Task.CompletedTask; }
}

public sealed class OfflineNoteQueue(OfflineSyncService sync) : IOfflineNoteQueue
{
    public Task QueueWorkOrderNoteAsync(Guid workOrderId, string message) => sync.QueueWorkOrderNoteAsync(workOrderId, message);
}
