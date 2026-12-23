using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using RentCare.Infrastructure;
using RentCare.Infrastructure.Http;
using RentCare.Shared.Mobile;
using RentCare.Shared.Services;

// Browser host for the MOBILE screens (tenant + worker). It renders exactly the same Razor components as the
// .NET MAUI Blazor Hybrid app (RentCare.Mobile), so the mobile UI can be demonstrated and tested without an
// emulator. Device features (camera, SecureStorage, SQLite offline cache) are only available in the MAUI app.
var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<MobileRoutes>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

var options = new RentCareClientOptions();
builder.Configuration.GetSection("RentCare").Bind(options);
// An empty ApiBaseUrl means "same site as this app" (the Render deployment)
if (string.IsNullOrWhiteSpace(options.ApiBaseUrl)) options.ApiBaseUrl = new Uri(new Uri(builder.HostEnvironment.BaseAddress), "/").ToString();
builder.Services.AddRentCareClient(options);
builder.Services.AddSingleton(new UiEnvironment { IsDemo = options.DataMode == DataMode.Demo, IsMobileApp = true, MobileAppUrl = options.MobileAppUrl, DashboardUrl = options.DashboardUrl, HostName = "Mobile UI · browser preview" });
builder.Services.AddSingleton<ToastService>();
builder.Services.AddSingleton<ISessionStore, BrowserSessionStore>();
builder.Services.AddSingleton<SessionPersistence>();
builder.Services.AddScoped<SignInRouter>();

var host = builder.Build();
// Not awaited: a sleeping server must never keep the app from opening. The call also wakes it up.
if (host.Services.GetService<ApiAuthService>() is { } apiAuth) _ = apiAuth.LoadDemoAccountsAsync();
await host.Services.GetRequiredService<SessionPersistence>().InitializeAsync();
await host.RunAsync();
