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
builder.Services.AddSingleton(new UiEnvironment { IsDemo = options.DataMode == DataMode.Demo, HostName = "Mobile UI · browser preview" });
builder.Services.AddSingleton<ToastService>();
builder.Services.AddSingleton<ISessionStore, BrowserSessionStore>();
builder.Services.AddSingleton<SessionPersistence>();

var host = builder.Build();
if (host.Services.GetService<ApiAuthService>() is { } apiAuth) await apiAuth.LoadDemoAccountsAsync();
await host.Services.GetRequiredService<SessionPersistence>().InitializeAsync();
await host.RunAsync();
