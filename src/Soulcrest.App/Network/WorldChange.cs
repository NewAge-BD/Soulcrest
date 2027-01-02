namespace Soulcrest.App.Network;

/// <summary>
/// The time between leaving a map, or the first login list, and the confirmed own character. Nothing known or received in that
/// time names its owner, so every area only holds it until the character is confirmed. One rule covers all of them: the same
/// uninterrupted connection, never back in time and at most two minutes.
/// </summary>
internal sealed class WorldChange(Func<string, (long Capture, object? Transport)> connection)
{
    internal static readonly TimeSpan Deadline = TimeSpan.FromMinutes(2);
    private readonly Func<string, (long Capture, object? Transport)> _connection = connection;
    private readonly Dictionary<string, Link> _links = new(StringComparer.Ordinal);

    internal static bool InTime(DateTimeOffset since, DateTimeOffset at) => at >= since && at - since <= Deadline;

    /// <summary>Holds a value of this connection. The deadline counts from <paramref name="since"/>.</summary>
    internal Held<T> Hold<T>(string stream, DateTimeOffset since, T value) where T : class
    {
        if (!_links.TryGetValue(stream, out var link) || !link.Unbroken)
            _links[stream] = link = new(this, stream, _connection(stream));
        return new(link, since, value);
    }

    /// <summary>
    /// A gap or an unreadable entry; "*" means every connection. Nothing held before it can be confirmed any more, not even a
    /// value a caller has already taken into its next step.
    /// </summary>
    internal void Interrupt(string stream)
    {
        if (stream == "*") _links.Clear();
        else _links.Remove(stream);
    }

    internal sealed class Link(WorldChange owner, string stream, (long Capture, object? Transport) opened)
    {
        internal string Stream => stream;
        internal bool Unbroken => owner._links.GetValueOrDefault(stream) == this && owner._connection(stream) == opened;
    }
}

/// <summary>A value waiting for its owner, together with the connection and the time it was true.</summary>
internal sealed class Held<T>(WorldChange.Link link, DateTimeOffset since, T value) where T : class
{
    internal string Stream => link.Stream;
    internal DateTimeOffset Since => since;

    /// <summary>Null once its connection was interrupted.</summary>
    internal T? Value => link.Unbroken ? value : null;

    internal T? On(string? stream) => link.Stream == stream ? Value : null;

    /// <summary>The value if this connection may still confirm it now.</summary>
    internal T? For(string? stream, DateTimeOffset at) => WorldChange.InTime(since, at) ? On(stream) : null;

    /// <summary>The same proof with updated contents.</summary>
    internal Held<T> With(T next) => new(link, since, next);
}
