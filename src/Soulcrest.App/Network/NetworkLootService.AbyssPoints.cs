using Soulcrest.App.Services;
using Soulcrest.Core.Network;

namespace Soulcrest.App.Network;

public sealed partial class NetworkLootService
{
    private const int AbyssPointItemId = 930100003;
    private CurrencyInventoryItem? _abyssWallet;
    private OwnCharacterContext? _abyssCharacter;
    private DateTimeOffset? _abyssAt;
    private bool _abyssPointRejected;
    private bool _abyssPointGainsQualified;
    private long _abyssPointRevision;
    private long? _abyssPointCaptureGeneration;

    /// <summary>The complete login list states the balance, so the first gain after it already counts.</summary>
    private void BindAbyssBaseline(CurrencyInventoryList? list, DateTimeOffset? observedAt, string stream)
    {
        if (list is null || _ownCharacter is null) return;
        var wallets = list.AllItems.Where(item => item.ItemId == AbyssPointItemId).ToArray();
        if (wallets is not [{ Container: CurrencyInventoryMessage.WalletContainer, InstanceKey: > 0, HasEquipmentData: false } wallet]) return;
        if (list.AllItems.Count(item => item.InstanceKey == wallet.InstanceKey) != 1) return;
        _abyssWallet = wallet;
        _abyssCharacter = _ownCharacter;
        _abyssAt = observedAt;
        _abyssPointCaptureGeneration = Capture.Generation;
        _abyssPointTransport = AbyssPointTransport(stream);
        _abyssSequence++;
    }

    private void ProcessAbyssInventoryChanges(CurrencyInventoryChanges? changes, DateTimeOffset at)
    {
        if (!Running || _ownCharacter is not { } own || _identity is null || _identityStream is not { } stream
            || own.Generation != _progressGeneration || _abyssPointRejected) return;
        if (changes is null)
        {
            ResetAbyssWallet();
            SafeEvent.Raise(Changed, "Abyss-Punkte-Netzwerkstatus");
            return;
        }
        var records = changes.AllChanges.Where(change => change.Item.ItemId == AbyssPointItemId
            || _abyssWallet is { } wallet && change.Item.InstanceKey == wallet.InstanceKey).ToArray();
        if (records.Length == 0) return;
        if (records is not [{ ModificationType: 1,
                Item: { ItemId: AbyssPointItemId, Container: CurrencyInventoryMessage.WalletContainer,
                    InstanceKey: > 0, HasEquipmentData: false } } record])
        {
            ResetAbyssWallet();
            SafeEvent.Raise(Changed, "Abyss-Punkte-Netzwerkstatus");
            return;
        }
        // User request 2026-11-24: count observed positive own-wallet differences for every
        // source. Reason bytes remain opaque; they do not classify rewards, spending or combat.
        var previous = _abyssWallet;
        if (changes.AllChanges.Count(change => change.Item.InstanceKey == record.Item.InstanceKey) != 1
            || own.ObservedAt is not { } ownAt || ownAt == default || at == default || at < ownAt
            || at > DateTimeOffset.UtcNow || _abyssAt is { } previousAt && at < previousAt
            || _abyssWallet is { } before && (!ReferenceEquals(_abyssCharacter, own)
                || before.InstanceKey != record.Item.InstanceKey)
            || previous is not null && (_abyssAt is null
                || _abyssPointCaptureGeneration != Capture.Generation
                || !ReferenceEquals(_abyssCharacter, own)
                || _abyssPointTransport is not { } transport || !ReferenceEquals(transport, AbyssPointTransport(stream))))
        {
            ResetAbyssWallet();
            SafeEvent.Raise(Changed, "Abyss-Punkte-Netzwerkstatus");
            return;
        }
        // Non-increasing observations update the base without negative income or new farm budget.
        // Both absolute counts are nonnegative I64 values, so their signed difference fits I64.
        var amount = previous is not null ? Math.Max(0, record.Item.Count - previous.Count) : 0;
        var captureGeneration = Capture.Generation;
        var revision = _abyssPointRevision;
        _abyssWallet = record.Item;
        _abyssCharacter = own;
        _abyssAt = at;
        _abyssPointCaptureGeneration = captureGeneration;
        _abyssPointTransport = AbyssPointTransport(stream);
        _abyssPointGainsQualified = previous is not null;
        var sequence = ++_abyssSequence;
        // Only a positive difference to a confirmed own balance is income.
        // This is independent of the unknown cumulative farm counter and any kill attribution.
        if (amount > 0)
        {
            var gain = new NetworkAbyssPointGain(at, sequence, own, amount);
            foreach (var subscriber in AbyssPointsGained?.GetInvocationList().Cast<Action<NetworkAbyssPointGain>>() ?? [])
            {
                if (!AbyssPointBindingMatches(own, stream, captureGeneration, revision)) break;
                try { subscriber(gain); }
                catch (Exception error) { LogFile.Error("Abyss-Punkte-Netzwerkereignis", error); }
            }
        }
        if (AbyssPointBindingMatches(own, stream, captureGeneration, revision))
            SafeEvent.Raise(Changed, "Abyss-Punkte-Netzwerkstatus");
    }

    private bool AbyssPointBindingMatches(OwnCharacterContext own, string stream, long captureGeneration, long revision) =>
        Running && Capture.Generation == captureGeneration && _progressGeneration == own.Generation
        && _abyssPointRevision == revision && !_abyssPointRejected && _identityStream == stream
        && ReferenceEquals(_ownCharacter, own) && ReferenceEquals(_abyssCharacter, own);

    private void ResetAbyssWallet()
    {
        RevokeWalletContinuity();
        _abyssPointRejected = true;
        ClearAbyssWallet();
    }

    private void ResetAbyssPointContext()
    {
        _abyssPointRejected = false;
        ClearAbyssWallet();
    }

    private void ClearAbyssWallet()
    {
        _abyssWallet = null;
        _abyssCharacter = null;
        _abyssAt = null;
        _abyssPointCaptureGeneration = null;
        _abyssPointTransport = null;
        _abyssPointGainsQualified = false;
        _abyssPointRevision++;
        _abyssSequence++;
    }
}
