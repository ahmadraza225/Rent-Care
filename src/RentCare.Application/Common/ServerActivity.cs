namespace RentCare.Application.Common;

/// <summary>Tells the UI when the server is slow to answer. The free hosting plan sleeps when nobody uses it and needs up to a minute to wake.</summary>
public sealed class ServerActivity
{
    private int _slow;
    public bool IsSlow => _slow > 0;
    public event Action? Changed;

    public async Task<T> WatchAsync<T>(Task<T> work)
    {
        if (await Task.WhenAny(work, Task.Delay(3500)) == work) return await work;
        Interlocked.Increment(ref _slow);
        Changed?.Invoke();
        try { return await work; }
        finally { Interlocked.Decrement(ref _slow); Changed?.Invoke(); }
    }
}
