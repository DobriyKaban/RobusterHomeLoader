using System.Collections.Concurrent;
using Serilog;

namespace Robuster.Extensibility;

public sealed class EventBus : IEventBus
{
    private readonly ConcurrentDictionary<Type, List<Delegate>> _handlers = new();

    public void Subscribe<T>(Action<T> handler) => Add(typeof(T), handler);

    public IDisposable SubscribeScoped<T>(Action<T> handler)
    {
        Add(typeof(T), handler);
        return new Subscription(() => Remove(typeof(T), handler));
    }

    public void Publish<T>(T eventData)
    {
        if (eventData is null || !_handlers.TryGetValue(typeof(T), out var list)) return;

        Delegate[] snapshot;
        lock (list) snapshot = [.. list];

        foreach (var del in snapshot)
        {
            try { ((Action<T>)del)(eventData); }
            catch (Exception ex) { Log.Error(ex, "EventBus handler failed for {Event}", typeof(T).Name); }
        }
    }

    private void Add(Type type, Delegate handler) =>
        _handlers.AddOrUpdate(type, _ => [handler], (_, list) => { lock (list) list.Add(handler); return list; });

    private void Remove(Type type, Delegate handler)
    {
        if (!_handlers.TryGetValue(type, out var list)) return;
        lock (list) list.Remove(handler);
    }

    private sealed class Subscription(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;
        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
