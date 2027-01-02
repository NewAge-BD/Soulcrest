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
    private sealed record AbyssFarmEntry(AbyssFarmTotalObservation? Farm, DateTimeOffset At, (long CharacterId, int ServerId)? Character);
    private Held<AbyssFarmEntry>? _abyssFarmEntry;

    private void ProcessAbyssFarmMessage(string stream, byte[] message, DateTimeOffset at)
    {
        if (!Running) return;
        if (_ownCharacter is null)
        {
            if (_abyssFarmEntry is not { } held || held.On(stream) is null) return;
            // Anything but a fresh complete fact leaves this entry without a farm total.
            _abyssFarmEntry = at >= held.Since && AbyssFarmTotalMessage.TryParse(message) is { } farm ? held.With(new(farm, at, null)) : null;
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
    private Held<AbyssFarmEntry> PrepareAbyssFarmEntry(string stream, DateTimeOffset at)
    {
        // A repeated preparation continues the same entry: the game does not send the total again for it.
        return _worldChange.Hold(stream, at,
            _ownCharacter is null && _abyssFarmEntry?.For(stream, at) is { Farm: not null } pending && at >= pending.At ? pending
            : _ownCharacter is { } own && _identityStream == stream && ReferenceEquals(_abyssFarmCharacter, own)
                && _abyssFarmAt is { } observed && observed <= at
                ? new(_abyssFarm, observed, (own.Identity.CharacterId, own.Identity.ServerId)) : new(null, default, null));
    }

    private void BindAbyssFarmBaseline(Held<AbyssFarmEntry>? held, string stream, DateTimeOffset at)
    {
        if (_ownCharacter is not { } own || held?.For(stream, at) is not { Farm: not null } entry
            || entry.At == default || entry.At > at || entry.At > DateTimeOffset.UtcNow
            || entry.Character is { } character && character != (own.Identity.CharacterId, own.Identity.ServerId)) return;
        _abyssFarmCharacter = own;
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
