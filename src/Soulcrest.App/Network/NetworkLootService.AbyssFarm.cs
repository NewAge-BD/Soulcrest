using Soulcrest.App.Services;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Network;

public sealed partial class NetworkLootService
{
    private OwnCharacterContext? _abyssFarmCharacter;
    private AbyssFarmTotalObservation? _abyssFarm;
    private DateTimeOffset? _abyssFarmAt;
    private long _abyssFarmRevision;
    private bool _abyssFarmRejected;
    private sealed record PendingAbyssFarmUpdate(string Stream, OwnCharacterContext Character,
        long CaptureGeneration, long Revision, DateTimeOffset At, AbyssFarmTotalObservation? Farm);
    /// <summary>
    /// The total and limit of a world entry arrive between its preparation and the own character. A map change on the same
    /// connection sends neither, so the last confirmed fact of the same character crosses it.
    /// </summary>
    private sealed record AbyssFarmEntry(string Stream, DateTimeOffset PreparedAt, AbyssFarmTotalObservation? Farm, DateTimeOffset At,
        (long CharacterId, int ServerId)? Character);
    private AbyssFarmEntry? _abyssFarmEntry;

    private void ProcessAbyssFarmMessage(string stream, byte[] message, DateTimeOffset at)
    {
        if (!Running) return;
        if (_ownCharacter is null)
        {
            if (_abyssFarmEntry is not { } entry || entry.Stream != stream) return;
            // Anything but a fresh complete fact leaves this entry without a farm total.
            _abyssFarmEntry = at >= entry.PreparedAt && AbyssFarmTotalMessage.TryParse(message) is { } farm
                ? entry with { Farm = farm, At = at, Character = null } : null;
            return;
        }
        if (_ownCharacter is not { } own || _identity is null || _identityStream != stream
            || own.Generation != _progressGeneration || _abyssFarmRejected) return;
        var observation = new PendingAbyssFarmUpdate(stream, own, Capture.Generation, _abyssFarmRevision, at,
            AbyssFarmTotalMessage.TryParse(message));
        EnqueueAbyssObservation(stream, isRank: false, () => ApplyAbyssFarmObservation(observation), isFarm: true);
    }

    private void ApplyAbyssFarmObservation(PendingAbyssFarmUpdate observation)
    {
        if (!AbyssFarmBindingMatches(observation)) return;
        if (observation.Farm is not { Total: var total } farm || observation.Character.ObservedAt is not { } ownAt
            || ownAt == default || observation.At == default || observation.At < ownAt
            || observation.At > DateTimeOffset.UtcNow
            || _abyssFarmAt is { } previousAt && observation.At < previousAt
            || _abyssFarm is { } previous && total < previous.Total)
        {
            ResetAbyssFarmContext(rejected: true);
            SafeEvent.Raise(Changed, "Abyss-Farmstand-Netzwerkstatus");
            return;
        }
        _abyssFarmCharacter = observation.Character;
        _abyssFarm = farm;
        _abyssFarmAt = observation.At;
        _abyssSequence++;
        // A server farm total confirms the cap's absolute counter, never a second AP gain.
        SafeEvent.Raise(Changed, "Abyss-Farmstand-Netzwerkstatus");
    }

    /// <summary>Called before the preparation resets the previous context.</summary>
    private AbyssFarmEntry PrepareAbyssFarmEntry(string stream, DateTimeOffset at)
    {
        // A repeated preparation continues the same entry: the game does not send the total again for it.
        if (_ownCharacter is null && _abyssFarmEntry is { Farm: not null } pending && pending.Stream == stream
            && at >= pending.PreparedAt && at >= pending.At && at - pending.PreparedAt <= EntryCandidateLifetime)
            return pending with { PreparedAt = at };
        return _ownCharacter is { } own && _identityStream == stream && ReferenceEquals(_abyssFarmCharacter, own)
            && _abyssFarmAt is { } observed && observed <= at
            ? new(stream, at, _abyssFarm, observed, (own.Identity.CharacterId, own.Identity.ServerId))
            : new(stream, at, null, default, null);
    }

    /// <summary>Between preparation and own character nothing else ties this stream to the entry.</summary>
    private void InvalidateAbyssFarmEntry(string stream)
    {
        if (stream == "*" || _abyssFarmEntry?.Stream == stream) _abyssFarmEntry = null;
    }

    /// <summary>Called before the own character resets the prepared context.</summary>
    private AbyssFarmEntry? ReadAbyssFarmEntry(string stream, OwnCharacterIdentity identity, DateTimeOffset at) =>
        _abyssFarmEntry is { Farm: not null } entry && entry.Stream == stream && entry.At <= at
            && at >= entry.PreparedAt && at - entry.PreparedAt <= EntryCandidateLifetime
            && (entry.Character is null || entry.Character == (identity.CharacterId, identity.ServerId)) ? entry : null;

    private void BindAbyssFarmBaseline(AbyssFarmEntry? entry)
    {
        if (_ownCharacter is null || entry is null || entry.At == default || entry.At > DateTimeOffset.UtcNow) return;
        _abyssFarmCharacter = _ownCharacter;
        _abyssFarm = entry.Farm;
        _abyssFarmAt = entry.At;
        _abyssSequence++;
    }

    private bool AbyssFarmBindingMatches(PendingAbyssFarmUpdate observation) => Running
        && Capture.Generation == observation.CaptureGeneration && _progressGeneration == observation.Character.Generation
        && _abyssFarmRevision == observation.Revision && !_abyssFarmRejected
        && _identityStream == observation.Stream && ReferenceEquals(_ownCharacter, observation.Character);

    private void ResetAbyssFarmContext(bool rejected = false)
    {
        _abyssFarmCharacter = null;
        _abyssFarm = null;
        _abyssFarmEntry = null;
        _abyssFarmAt = null;
        _abyssFarmRejected = rejected;
        _abyssFarmRevision++;
        var remaining = _abyssObservations.Where(observation => !observation.IsFarm).ToArray();
        _abyssObservations.Clear();
        foreach (var observation in remaining) _abyssObservations.Enqueue(observation);
        _abyssSequence++;
    }
}
