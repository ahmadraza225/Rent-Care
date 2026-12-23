using RentCare.Application.Common;
using Microsoft.Extensions.DependencyInjection;
using RentCare.Application.Interfaces;
using RentCare.Infrastructure.AI;
using RentCare.Infrastructure.Caching;
using RentCare.Infrastructure.Demo;
using RentCare.Infrastructure.Http;
using RentCare.Infrastructure.Realtime;

namespace RentCare.Infrastructure;

public enum DataMode
{
    /// <summary>In-memory demo services inside the app. No backend required. Data resets on restart.</summary>
    Demo,
    /// <summary>HTTP services calling RentCare.Api (which Ahmed connects to Supabase).</summary>
    Api
}

public sealed class RentCareClientOptions
{
    public DataMode DataMode { get; set; } = DataMode.Demo;
    public string ApiBaseUrl { get; set; } = "https://localhost:7180/";
    public int DemoLatencyMs { get; set; } = 250;
    /// <summary>Address of the tenant/worker app when it is hosted next to the dashboard, e.g. "/mobile/".</summary>
    public string? MobileAppUrl { get; set; }
    /// <summary>Address of the manager dashboard when it is hosted next to the tenant/worker app, e.g. "/".</summary>
    public string? DashboardUrl { get; set; }
}

public static class DependencyInjection
{
    /// <summary>
    /// Registers every application service for a client app (Web PWA, MAUI, Mobile preview).
    /// This is the ONLY place that decides between demo and real implementations.
    /// </summary>
    public static IServiceCollection AddRentCareClient(this IServiceCollection services, RentCareClientOptions options)
    {
        services.AddSingleton(options);
        services.AddMemoryCache();
        services.AddSingleton<ICacheService, MemoryCacheService>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<ServerActivity>();

        if (options.DataMode == DataMode.Demo)
        {
            services.AddSingleton(new DemoOptions { LatencyMs = options.DemoLatencyMs });
            services.AddSingleton<DemoDataStore>();
            services.AddSingleton<DemoEventBus>();
            services.AddSingleton<IRealtimeNotifier, DemoRealtimeNotifier>();
            services.AddSingleton<IAuthService, DemoAuthService>();
            services.AddSingleton<ICurrentUserContext, AuthCurrentUserContext>();
            services.AddSingleton<IRealtimeClient, DemoRealtimeClient>();
            services.AddDemoApplicationServices();
            services.AddSingleton<IKnowledgeRetriever>(sp =>
            {
                var store = sp.GetRequiredService<DemoDataStore>();
                return new LexicalKnowledgeRetriever(() => { lock (store.Sync) return store.Documents.ToList(); });
            });
            services.AddSingleton<IAIService, RetrievalOnlyAIService>();
        }
        else
        {
            services.AddSingleton<ApiSessionStore>();
            services.AddSingleton(sp => new HttpClient { BaseAddress = new Uri(options.ApiBaseUrl), Timeout = TimeSpan.FromSeconds(120) });
            services.AddSingleton<ApiClient>();
            services.AddSingleton<ApiAuthService>();
            services.AddSingleton<IAuthService>(sp => sp.GetRequiredService<ApiAuthService>());
            services.AddSingleton<ICurrentUserContext, AuthCurrentUserContext>();
            services.AddSingleton<IRealtimeClient>(sp => new SignalRRealtimeClient(options.ApiBaseUrl, sp.GetRequiredService<ApiSessionStore>()));
            services.AddSingleton<IInvitationService, ApiInvitationService>();
            services.AddSingleton<IPropertyService, ApiPropertyService>();
            services.AddSingleton<IUnitService, ApiUnitService>();
            services.AddSingleton<ITenantService, ApiTenantService>();
            services.AddSingleton<IWorkerService, ApiWorkerService>();
            services.AddSingleton<IMaintenanceRequestService, ApiMaintenanceRequestService>();
            services.AddSingleton<IWorkOrderService, ApiWorkOrderService>();
            services.AddSingleton<INotificationService, ApiNotificationService>();
            services.AddSingleton<INoticeService, ApiNoticeService>();
            services.AddSingleton<IDocumentService, ApiDocumentService>();
            services.AddSingleton<IDashboardService, ApiDashboardService>();
            services.AddSingleton<IAIService, ApiAIService>();
        }
        return services;
    }

    /// <summary>Demo implementations of the business services. Also used by RentCare.Api in its "Demo" data mode.</summary>
    public static IServiceCollection AddDemoApplicationServices(this IServiceCollection services, bool scoped = false)
    {
        void Add<TService, TImpl>() where TService : class where TImpl : class, TService
        {
            if (scoped) services.AddScoped<TService, TImpl>(); else services.AddSingleton<TService, TImpl>();
        }
        Add<IInvitationService, DemoInvitationService>();
        Add<IPropertyService, DemoPropertyService>();
        Add<IUnitService, DemoUnitService>();
        Add<ITenantService, DemoTenantService>();
        Add<IWorkerService, DemoWorkerService>();
        Add<IMaintenanceRequestService, DemoMaintenanceRequestService>();
        Add<IWorkOrderService, DemoWorkOrderService>();
        Add<INotificationService, DemoNotificationService>();
        Add<INoticeService, DemoNoticeService>();
        Add<IDocumentService, DemoDocumentService>();
        Add<IDashboardService, DemoDashboardService>();
        return services;
    }
}
