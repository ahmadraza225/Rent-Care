using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using RentCare.Infrastructure;
using RentCare.Infrastructure.Http;
using RentCare.Shared.Services;
using RentCare.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// wwwroot/appsettings.json → "RentCare": { "DataMode": "Demo" | "Api", "ApiBaseUrl": "..." }
var options = new RentCareClientOptions();
builder.Configuration.GetSection("RentCare").Bind(options);
// An empty ApiBaseUrl means "same site as this app" (the Render deployment)
if (string.IsNullOrWhiteSpace(options.ApiBaseUrl)) options.ApiBaseUrl = new Uri(new Uri(builder.HostEnvironment.BaseAddress), "/").ToString();

builder.Services.AddRentCareClient(options);
builder.Services.AddSingleton(new UiEnvironment { IsDemo = options.DataMode == DataMode.Demo, IsMobileApp = false, MobileAppUrl = options.MobileAppUrl, DashboardUrl = options.DashboardUrl, HostName = "Web dashboard (Blazor WebAssembly PWA)" });
builder.Services.AddSingleton<ToastService>();
builder.Services.AddSingleton<ISessionStore, BrowserSessionStore>();
builder.Services.AddSingleton<SessionPersistence>();
builder.Services.AddScoped<SignInRouter>();

var host = builder.Build();
// Not awaited: a sleeping server must never keep the app from opening. The call also wakes it up.
if (host.Services.GetService<ApiAuthService>() is { } apiAuth) _ = apiAuth.LoadDemoAccountsAsync();
await host.Services.GetRequiredService<SessionPersistence>().InitializeAsync();
await host.RunAsync();
