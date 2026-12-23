using Microsoft.AspNetCore.Components;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;

namespace RentCare.Shared.Services;

/// <summary>Opens the right app after signing in: managers use the dashboard, tenants and workers the mobile app.</summary>
public sealed class SignInRouter(IAuthService auth, NavigationManager nav, UiEnvironment env, SessionPersistence persistence)
{
    /// <summary>True when the signed-in person belongs in the other app and it is hosted next to this one.</summary>
    public bool BelongsElsewhere => auth.CurrentUser is { } me && OtherApp(me.Role) is not null;

    public async Task GoAsync(string? returnUrl = null)
    {
        if (auth.CurrentUser is not { } me) return;
        await persistence.SaveAsync(); // the other app reads the session from the browser
        if (OtherApp(me.Role) is { } other) nav.NavigateTo(other, forceLoad: true);
        else if (env.IsMobileApp) nav.NavigateTo(me.Role switch { UserRole.Tenant => "tenant", UserRole.Worker => "worker", _ => "" }, replace: true);
        else nav.NavigateTo(IsLocalPage(returnUrl) ? returnUrl! : "", replace: true);
    }

    private string? OtherApp(UserRole role)
    {
        var staff = role is UserRole.Manager or UserRole.Admin;
        var url = staff == env.IsMobileApp ? staff ? env.DashboardUrl : env.MobileAppUrl : null;
        return string.IsNullOrWhiteSpace(url) ? null : url;
    }

    /// <summary>The return address comes from the URL, so it may only name a page of this app.</summary>
    private static bool IsLocalPage(string? url) =>
        !string.IsNullOrEmpty(url) && url[0] is not ('/' or '\\') && !url.Contains(':') && !url.StartsWith("login") && !url.StartsWith("register");
}
