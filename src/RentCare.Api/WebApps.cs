using Microsoft.AspNetCore.StaticFiles;

namespace RentCare.Api;

/// <summary>
/// Serves the published Blazor apps when they are present in wwwroot (the Docker image puts them there):
/// the manager dashboard at / and the tenant/worker app at /mobile/. One origin, so no CORS is needed.
/// </summary>
public static class WebApps
{
    public static bool TryUseWebApps(this WebApplication app)
    {
        var files = app.Environment.WebRootFileProvider;
        if (!files.GetFileInfo("index.html").Exists) return false;

        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".dat"] = types.Mappings[".blat"] = types.Mappings[".pdb"] = "application/octet-stream";
        types.Mappings[".webmanifest"] = "application/manifest+json";

        app.Use((ctx, next) =>
        {
            if (ctx.Request.Path == "/mobile") { ctx.Response.Redirect("/mobile/"); return Task.CompletedTask; }
            // Prefer the Brotli files created by "dotnet publish"
            if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path.Value is { } path && Path.HasExtension(path)
                && ctx.Request.Headers.AcceptEncoding.ToString().Contains("br") && types.TryGetContentType(path, out var type)
                && files.GetFileInfo(path + ".br").Exists)
            {
                ctx.Items["br"] = type;
                ctx.Request.Path = path + ".br";
            }
            return next(ctx);
        });
        types.Mappings[".br"] = "application/octet-stream";

        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            ContentTypeProvider = types,
            OnPrepareResponse = f =>
            {
                var headers = f.Context.Response.Headers;
                headers.Vary = "Accept-Encoding";
                if (f.Context.Items["br"] is string original) { headers.ContentType = original; headers.ContentEncoding = "br"; }
                // Files below _framework have a content hash in their name; everything else must be revalidated
                headers.CacheControl = f.Context.Request.Path.Value!.Contains("/_framework/") && !f.Context.Request.Path.Value.Contains("blazor.webassembly.js")
                    ? "public, max-age=31536000, immutable" : "no-cache";
            }
        });
        return true;
    }

    /// <summary>Client-side routes. Unknown /api and /hubs addresses stay 404.</summary>
    public static void MapWebAppRoutes(this WebApplication app)
    {
        app.MapFallback("/api/{**path}", () => Results.NotFound());
        app.MapFallback("/hubs/{**path}", () => Results.NotFound());
        app.MapFallbackToFile("/mobile/{*path:nonfile}", "mobile/index.html");
        app.MapFallbackToFile("index.html");
    }
}
