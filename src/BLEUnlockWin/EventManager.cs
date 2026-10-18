namespace BLEUnlockWin;

/// <summary>
/// Event manager for pub/sub pattern with type-safe handlers
/// </summary>
public class EventManager : IDisposable
{
    private readonly List<Action<object?>> _handlers = new();
    private bool _disposed;

    /// <summary>
    /// Subscribe a generic action handler for any type (including value types like int)
    /// </summary>
    public void Subscribe<T>(Action<T> handler)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(EventManager));
        
        _handlers.Add(new Action<object?>(data =>
        {
            try
            {
                handler((T)data!);
            }
            catch { } // Handle gracefully - don't stop on errors
        }));
    }

    /// <summary>
    /// Subscribe a simple action handler for non-generic types
    /// </summary>
    public void Subscribe(Action<object?> handler)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(EventManager));
        
        _handlers.Add(handler);
    }

    /// <summary>
    /// Publish an event to all subscribers
    /// </summary>
    public void Publish(object? data)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(EventManager));
        
        foreach (var handler in _handlers)
        {
            try
            {
                handler(data);
            }
            catch
            {
                // Handle gracefully - don't stop on errors
            }
        }
    }

    /// <summary>
    /// Unsubscribe all handlers
    /// </summary>
    public void Unsubscribe<T>()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(EventManager));
        
        _handlers.Clear();
    }

    /// <summary>
    /// Dispose the event manager
    /// </summary>
    public void Dispose()
    {
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    ~EventManager()
    {
        if (!_disposed)
        {
            Dispose();
        }
    }
}
