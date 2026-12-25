namespace DuoView.App;

/// <summary>Allows one DuoView per Windows session.</summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;

    public bool IsFirst { get; }

    public SingleInstance()
    {
        _mutex = new Mutex(false, @"Local\DuoView.SingleInstance", out var created);
        IsFirst = created;
    }

    public void Dispose() => _mutex.Dispose();
}
