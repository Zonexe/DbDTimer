namespace DbDTimer.Core.Events;

/// <summary>Simple in-process event bus (type-keyed publish/subscribe).</summary>
public interface IEventBus
{
    void Subscribe<T>(Action<T> handler);
    void Unsubscribe<T>(Action<T> handler);
    void Publish<T>(T message);
}

public sealed class EventBus : IEventBus
{
    private readonly Dictionary<Type, Delegate> _handlers = new();
    private readonly object _lock = new();

    public void Subscribe<T>(Action<T> handler)
    {
        lock (_lock)
        {
            _handlers.TryGetValue(typeof(T), out var existing);
            _handlers[typeof(T)] = existing is null ? handler : (Action<T>)Delegate.Combine(existing, handler);
        }
    }

    public void Unsubscribe<T>(Action<T> handler)
    {
        lock (_lock)
        {
            if (!_handlers.TryGetValue(typeof(T), out var existing))
            {
                return;
            }

            var remaining = (Action<T>?)Delegate.Remove(existing, handler);
            if (remaining is null)
            {
                _handlers.Remove(typeof(T));
            }
            else
            {
                _handlers[typeof(T)] = remaining;
            }
        }
    }

    public void Publish<T>(T message)
    {
        Delegate snapshot;
        lock (_lock)
        {
            if (!_handlers.TryGetValue(typeof(T), out var handlers))
            {
                return;
            }

            snapshot = handlers;
        }

        ((Action<T>)snapshot)(message);
    }
}

/// <summary>Published when a survivor down is detected during an active match.</summary>
public sealed record DownDetectedEvent(Core.Models.DownEvent Down);

/// <summary>Published when the user stops the timer (match over, awaiting save).</summary>
public sealed record TimerStoppedEvent(Core.Models.MatchRecord Draft);
