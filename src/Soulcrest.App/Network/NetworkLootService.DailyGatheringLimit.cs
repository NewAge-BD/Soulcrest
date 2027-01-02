using Soulcrest.App.Services;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Network;

public sealed record NetworkDailyGatheringLimitSnapshot(int? Count, DateTimeOffset At);

public sealed partial class NetworkLootService
{
    // The server also sends the initial total, Prepare and full Own on one stream without a 3620 prefix.
    private sealed record UnprefixedGatheringEntry(NetworkDailyGatheringLimitSnapshot? Initial, DateTimeOffset? PreparedAt = null,
        (long CharacterId, int ServerId)? ConfirmedCharacter = null);

    private Held<UnprefixedGatheringEntry>? _unprefixedGatheringEntry;
    private NetworkDailyGatheringLimitSnapshot? _dailyGatheringLimit;
    private long _dailyGatheringMessageRevision;

    public NetworkDailyGatheringLimitSnapshot? DailyGatheringLimit
    {
        get { lock (_gate) return Running && _ownCharacter is not null ? _dailyGatheringLimit : null; }
    }

    public event Action? DailyGatheringLimitChanged;

    private void ProcessDailyGatheringLimitMessage(string stream, ushort opcode, byte[] message, DateTimeOffset at)
    {
        if (!Running) return;
        _dailyGatheringMessageRevision++;
        if (_ownCharacter is null)
        {
            if (_entryCandidate is not { } entry)
            {
                BufferUnprefixedGatheringEntry(stream, opcode, message, at);
                return;
            }
            if (entry.For(stream, at) is not { GatheringLimitRejected: false } candidate) return;
            if (!candidate.Prepared && opcode == DailyGatheringLimitMessage.InitialOpcode
                && candidate.GatheringLimit is null && DailyGatheringLimitMessage.TryParse(message) is { } initial)
                candidate.GatheringLimit = new(initial, at);
            else
            {
                candidate.GatheringLimit = null;
                candidate.GatheringLimitRejected = true;
            }
            return;
        }

        if (_identityStream != stream || opcode != DailyGatheringLimitMessage.UpdateOpcode
            || at < _ownCharacter.ObservedAt || at < _dailyGatheringLimit?.At) return;
        _dailyGatheringLimit = new(DailyGatheringLimitMessage.TryParse(message), at);
        SafeEvent.Raise(DailyGatheringLimitChanged, "Sammel-Tagesstand");
    }

    private void BufferUnprefixedGatheringEntry(string stream, ushort opcode, byte[] message, DateTimeOffset at)
    {
        if (_unprefixedGatheringEntry is { Value: not null } held && WorldChange.InTime(held.Since, at))
        {
            // Any repeated initial or unexpected update on the same stream invalidates the transaction.
            if (held.On(stream) is { } existing) _unprefixedGatheringEntry = held.With(existing with { Initial = null });
            return;
        }
        _unprefixedGatheringEntry = opcode != DailyGatheringLimitMessage.InitialOpcode ? null
            : _worldChange.Hold<UnprefixedGatheringEntry>(stream, at, new(DailyGatheringLimitMessage.TryParse(message) is { } count
                ? new(count, at) : null));
    }

    private Held<UnprefixedGatheringEntry>? PrepareUnprefixedGatheringEntry(string stream, DateTimeOffset at)
    {
        if (_unprefixedGatheringEntry?.For(stream, at) is { Initial: not null, PreparedAt: null } pending)
            return _unprefixedGatheringEntry.With(pending with { PreparedAt = at });

        // A second Prepare/Own can follow the initial login on the same transport without resending FFA7.
        // Only a fresh entry baseline can cross it; a recent gathering update is a different source.
        if (_identityStream == stream && _ownCharacter is { ObservedAt: { } ownAt } own
            && _dailyGatheringLimit is { Count: not null } initial && initial.At <= ownAt && ownAt <= at
            && WorldChange.InTime(initial.At, at))
            return _worldChange.Hold<UnprefixedGatheringEntry>(stream, initial.At,
                new(initial, at, (own.Identity.CharacterId, own.Identity.ServerId)));

        return null;
    }

    private static NetworkDailyGatheringLimitSnapshot? ReadUnprefixedGatheringBaseline(Held<UnprefixedGatheringEntry>? held,
        string stream, OwnCharacterIdentity identity, DateTimeOffset at) =>
        held?.For(stream, at) is { PreparedAt: { } prepared } pending && prepared <= at
            && (pending.ConfirmedCharacter is null || pending.ConfirmedCharacter == (identity.CharacterId, identity.ServerId))
            ? pending.Initial : null;
}
