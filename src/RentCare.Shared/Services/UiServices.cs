using RentCare.Application.Common;

namespace RentCare.Shared.Services;

/// <summary>Facts about the host the UI needs (set by each app's Program.cs / MauiProgram.cs).</summary>
public sealed class UiEnvironment
{
    public bool IsDemo { get; init; } = true;
    public string DataModeLabel => IsDemo ? "Demo data (in-memory)" : "Live API";
    public string HostName { get; init; } = "Web";
    public string Version { get; init; } = "1.0.0";
    public bool IsMobileApp { get; init; }
    /// <summary>Set when both apps are hosted together, so everyone can sign in on either one.</summary>
    public string? MobileAppUrl { get; init; }
    public string? DashboardUrl { get; init; }
}

public enum ToastKind { Success, Error, Info }

public sealed record ToastMessage(Guid Id, ToastKind Kind, string Title, string? Detail);

/// <summary>App-wide toast notifications (feedback after actions).</summary>
public sealed class ToastService
{
    private readonly List<ToastMessage> _items = new();
    public IReadOnlyList<ToastMessage> Items => _items;
    public event Action? Changed;

    public void Success(string title, string? detail = null) => Show(ToastKind.Success, title, detail);
    public void Error(string title, string? detail = null) => Show(ToastKind.Error, title, detail);
    public void Info(string title, string? detail = null) => Show(ToastKind.Info, title, detail);

    public void Error(Exception ex) => Show(ToastKind.Error, "Action failed", ErrorText.From(ex));

    private void Show(ToastKind kind, string title, string? detail)
    {
        var t = new ToastMessage(Guid.NewGuid(), kind, title, detail);
        _items.Add(t);
        if (_items.Count > 4) _items.RemoveAt(0);
        Changed?.Invoke();
        _ = Task.Delay(kind == ToastKind.Error ? 7000 : 4200).ContinueWith(_ => Dismiss(t.Id));
    }

    public void Dismiss(Guid id)
    {
        if (_items.RemoveAll(i => i.Id == id) > 0) Changed?.Invoke();
    }
}

public static class ErrorText
{
    /// <summary>Turns any exception into a message that is safe and useful to show users.</summary>
    public static string From(Exception ex) => ex switch
    {
        ValidationFailedException v => v.Message,
        RentCareException r => r.Message,
        TaskCanceledException => "The request timed out. Please try again.",
        HttpRequestException => "Can't reach the server. Check your connection.",
        _ => "Something unexpected happened. Please try again."
    };
}

/// <summary>Optional host service (MAUI) that queues worker notes while offline.</summary>
public interface IOfflineNoteQueue
{
    Task QueueWorkOrderNoteAsync(Guid workOrderId, string message);
}
