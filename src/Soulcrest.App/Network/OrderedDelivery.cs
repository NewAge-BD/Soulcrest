using Soulcrest.App.Services;

namespace Soulcrest.App.Network;

/// <summary>
/// Hands observations of one kind to all listeners. Every listener gets each of them once and in order, also when a listener causes
/// the next one: without that, a recorder that drops older sequence numbers would lose a real gain.
/// </summary>
internal sealed class OrderedDelivery<T>(string source, int capacity, bool logDetails = true)
{
    private readonly Queue<(T Item, Func<T, bool> StillValid, Func<Action<T>?> Listeners)> _waiting = [];
    private bool _delivering;

    /// <summary>Called from a listener, this only queues; the running delivery continues with it.</summary>
    /// <param name="stillValid">Asked before every single listener, because the previous one may have ended the login.</param>
    /// <returns>False when they do not all fit. Then none was taken, and the caller decides what the gap means.</returns>
    public bool Send(IReadOnlyCollection<T> items, Func<T, bool> stillValid, Func<Action<T>?> listeners)
    {
        if (items.Count > capacity - _waiting.Count) return false;
        foreach (var item in items) _waiting.Enqueue((item, stillValid, listeners));
        if (_delivering) return true;
        _delivering = true;
        try
        {
            while (_waiting.TryDequeue(out var next))
                SafeEvent.Raise(next.Listeners(), next.Item, source, () => next.StillValid(next.Item), logDetails);
        }
        finally { _delivering = false; }
        return true;
    }

    public bool Send(T item, Func<T, bool> stillValid, Func<Action<T>?> listeners) => Send([item], stillValid, listeners);

    public void Clear() => _waiting.Clear();
}
