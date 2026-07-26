namespace YeonsikPresence.Services;

public sealed class SingleInstanceService : IDisposable
{
    private readonly Mutex _mutex;
    public bool IsFirstInstance { get; }
    public SingleInstanceService()
    {
        _mutex = new Mutex(true, "Local\\YeonsikPresence.Singleton", out var created);
        IsFirstInstance = created;
    }
    public void Dispose() { if (IsFirstInstance) _mutex.ReleaseMutex(); _mutex.Dispose(); }
}
