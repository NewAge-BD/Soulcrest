using Soulcrest.Core.Network;

namespace Soulcrest.App.Network;

public sealed partial class NetworkLootService
{
    private enum WalletTransition { Candidate, Prepared, Rebinding }

    // One-use RAM comparison bases, never a persisted balance or an entry identity.
    // A map change sends no inventory list and keeps the wallet instances, so only an uninterrupted,
    // already observed transport may carry them across a new Own. Every map change has its own deadline.
    private sealed class WalletContinuity(OwnCharacterIdentity identity, string stream,
        GameMessageStream transport, long captureGeneration, DateTimeOffset startedAt, WalletTransition stage)
    {
        public OwnCharacterIdentity Identity { get; } = identity;
        public string Stream { get; } = stream;
        public GameMessageStream Transport { get; } = transport;
        public long CaptureGeneration { get; } = captureGeneration;
        public (CurrencyInventoryItem Wallet, DateTimeOffset FactAt, bool Qualified)? AbyssPoints { get; set; }
        public (CurrencyInventoryItem? Unbound, CurrencyInventoryItem? Bound, DateTimeOffset? BaselineAt)? Kina { get; set; }
        public DateTimeOffset StartedAt { get; } = startedAt;
        public DateTimeOffset LatestAt { get; set; } = startedAt;
        public WalletTransition Stage { get; set; } = stage;
        public int? CandidateEntity { get; set; }
        public bool Resetting { get; set; }
    }

    private WalletContinuity? _walletContinuity;
    private GameMessageStream? _abyssPointTransport;

    private GameMessageStream? AbyssPointTransport(string stream) =>
        Capture.TransportOf(stream);

    private void RevokeWalletContinuity() => _walletContinuity = null;

    private bool WalletContinuityMatches(WalletContinuity continuity, string stream, DateTimeOffset at) =>
        Running && continuity.Stream == stream && continuity.CaptureGeneration == Capture.Generation
        && ReferenceEquals(continuity.Transport, AbyssPointTransport(stream))
        && at != default && at >= continuity.LatestAt && at <= DateTimeOffset.UtcNow
        && at - continuity.StartedAt <= EntryCandidateLifetime;

    private void ExpireWalletContinuity(string stream, DateTimeOffset at)
    {
        if (_walletContinuity is { } continuity && continuity.Stream == stream
            && !WalletContinuityMatches(continuity, stream, at))
            RevokeWalletContinuity();
    }

    private WalletContinuity? CaptureWalletContinuity(string stream, DateTimeOffset at, WalletTransition stage)
    {
        // An in-flight callback may have queued older inventory that the Own reset discards.
        // Such a dispatch is deliberately not a continuity proof.
        if (_dispatchingAbyssObservations || !Running || _ownCharacter is not { } own
            || _identityStream != stream || own.Generation != _progressGeneration
            || own.ObservedAt is not { } ownAt || ownAt == default
            || at == default || at < ownAt || at > DateTimeOffset.UtcNow
            || AbyssPointTransport(stream) is not { } transport)
        {
            RevokeWalletContinuity();
            return null;
        }
        var continuity = new WalletContinuity(own.Identity, stream, transport, Capture.Generation, at, stage)
        {
            AbyssPoints = ReferenceEquals(_abyssCharacter, own) && !_abyssPointRejected
                && _abyssPointCaptureGeneration == Capture.Generation && ReferenceEquals(transport, _abyssPointTransport)
                && _abyssWallet is { Count: >= 0, InstanceKey: > 0, Container: CurrencyInventoryMessage.WalletContainer,
                    HasEquipmentData: false } wallet
                && _abyssAt is { } factAt && factAt != default && at >= factAt ? (wallet, factAt, _abyssPointGainsQualified) : null,
            Kina = ReferenceEquals(_kinaCharacter, own) && !_kinaFormatRejected && (_unboundKina ?? _boundKina) is not null
                ? (_unboundKina, _boundKina, _kinaBaselineAt) : null,
        };
        if (continuity is { AbyssPoints: null, Kina: null })
        {
            RevokeWalletContinuity();
            return null;
        }
        return _walletContinuity = continuity;
    }

    private WalletContinuity? BeginWalletCandidate(string stream, OwnEntryCandidate? candidate, DateTimeOffset at)
    {
        if (candidate is null || _walletContinuity is not null || _ownCharacter is not { } own
            || candidate.CharacterId != own.Identity.CharacterId)
        {
            RevokeWalletContinuity();
            return null;
        }
        var continuity = CaptureWalletContinuity(stream, at, WalletTransition.Candidate);
        if (continuity is not null) continuity.CandidateEntity = candidate.EntityKey;
        return continuity;
    }

    private WalletContinuity? PrepareWalletContinuity(string stream, DateTimeOffset at)
    {
        if (_walletContinuity is not { } continuity)
            return CaptureWalletContinuity(stream, at, WalletTransition.Prepared);
        if (continuity.Resetting || continuity.Stage != WalletTransition.Candidate || !WalletContinuityMatches(continuity, stream, at)
            || _entryCandidate is not { Prepared: false } candidate || candidate.Stream != stream
            || candidate.CharacterId != continuity.Identity.CharacterId || candidate.EntityKey != continuity.CandidateEntity)
        {
            RevokeWalletContinuity();
            return null;
        }
        continuity.Stage = WalletTransition.Prepared;
        continuity.LatestAt = at;
        return continuity;
    }

    private WalletContinuity? BeginWalletRebind(string stream, OwnCharacterIdentity identity, DateTimeOffset at)
    {
        var continuity = _walletContinuity ?? CaptureWalletContinuity(stream, at, WalletTransition.Rebinding);
        if (continuity is null) return null;
        if (continuity.Resetting || !WalletContinuityMatches(continuity, stream, at)
            || continuity.Identity.CharacterId != identity.CharacterId || continuity.Identity.ServerId != identity.ServerId
            || continuity.Stage == WalletTransition.Candidate
            || continuity.Stage == WalletTransition.Rebinding && _ownCharacter is null
            || continuity.CandidateEntity is { } entity && (identity.EntityKey != entity
                || _entryCandidate is not { Prepared: true }))
        {
            RevokeWalletContinuity();
            return null;
        }
        continuity.Stage = WalletTransition.Rebinding;
        continuity.LatestAt = at;
        return continuity;
    }

    private void BindWalletContinuity(WalletContinuity? continuity, string stream, DateTimeOffset at)
    {
        if (continuity is null || !ReferenceEquals(_walletContinuity, continuity)) return;
        // Consume before any later service callback. Rebinding is not an acquisition fact.
        RevokeWalletContinuity();
        if (!WalletContinuityMatches(continuity, stream, at) || _ownCharacter is not { } own
            || continuity.Identity.CharacterId != own.Identity.CharacterId || continuity.Identity.ServerId != own.Identity.ServerId)
            return;
        if (continuity.AbyssPoints is { } points)
        {
            _abyssWallet = points.Wallet;
            _abyssCharacter = own;
            _abyssAt = points.FactAt;
            _abyssPointCaptureGeneration = continuity.CaptureGeneration;
            _abyssPointTransport = continuity.Transport;
            _abyssPointGainsQualified = points.Qualified;
            _abyssSequence++;
        }
        if (continuity.Kina is { } kina)
        {
            _kinaCharacter = own;
            _unboundKina = kina.Unbound;
            _boundKina = kina.Bound;
            _kinaBaselineAt = kina.BaselineAt;
        }
    }

    private static void CompleteWalletTransitionReset(WalletContinuity? continuity)
    {
        if (continuity is not null) continuity.Resetting = false;
    }

    private void ObserveSuspendedInventory(string stream, ushort opcode, byte[] message, DateTimeOffset at)
    {
        if (_walletContinuity is not { } continuity || continuity.Stream != stream) return;
        if (!WalletContinuityMatches(continuity, stream, at) || opcode == 0x5611)
        {
            RevokeWalletContinuity();
            return;
        }
        var changes = CurrencyInventoryMessage.TryParseChanges(message);
        if (changes is null)
        {
            RevokeWalletContinuity();
            return;
        }
        // Each wallet is only as good as its last complete fact; a change to one says nothing about the others.
        if (continuity.AbyssPoints is { } points && Touches(points.Wallet, AbyssPointItemId)) continuity.AbyssPoints = null;
        if (continuity.Kina is { } kina)
        {
            if (Touches(kina.Unbound, CurrencyInventoryMessage.UnboundKinaItemId)) kina.Unbound = null;
            if (Touches(kina.Bound, CurrencyInventoryMessage.BoundKinaItemId)) kina.Bound = null;
            continuity.Kina = (kina.Unbound ?? kina.Bound) is null ? null : kina;
        }
        if (continuity is { AbyssPoints: null, Kina: null }) RevokeWalletContinuity();
        else continuity.LatestAt = at;

        bool Touches(CurrencyInventoryItem? wallet, int itemId) => changes.AllChanges.Any(change =>
            change.Item.ItemId == itemId || wallet is not null && change.Item.InstanceKey == wallet.InstanceKey);
    }
}
