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

builder.Services.AddRentCareClient(options);
builder.Services.AddSingleton(new UiEnvironment { IsDemo = options.DataMode == DataMode.Demo, HostName = "Web dashboard (Blazor WebAssembly PWA)" });
builder.Services.AddSingleton<ToastService>();
builder.Services.AddSingleton<ISessionStore, BrowserSessionStore>();
builder.Services.AddSingleton<SessionPersistence>();

var host = builder.Build();
if (host.Services.GetService<ApiAuthService>() is { } apiAuth) await apiAuth.LoadDemoAccountsAsync();
await host.Services.GetRequiredService<SessionPersistence>().InitializeAsync();
await host.RunAsync();
