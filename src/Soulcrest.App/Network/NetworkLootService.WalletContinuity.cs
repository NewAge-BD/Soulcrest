using Soulcrest.Core.Network;

namespace Soulcrest.App.Network;

public sealed partial class NetworkLootService
{
    private enum WalletTransition { Candidate, Prepared, Rebinding }

    // One-use RAM comparison bases, never a persisted balance or an entry identity.
    // A map change sends no inventory list and keeps the wallet instances, so only an uninterrupted,
    // already observed transport may carry them across a new Own. Every map change has its own deadline.
    private sealed class WalletContinuity(OwnCharacterIdentity identity, DateTimeOffset startedAt, WalletTransition stage)
    {
        public OwnCharacterIdentity Identity { get; } = identity;
        public (CurrencyInventoryItem Wallet, DateTimeOffset FactAt, bool Qualified)? AbyssPoints { get; set; }
        public (CurrencyInventoryItem? Unbound, CurrencyInventoryItem? Bound, DateTimeOffset? BaselineAt)? Kina { get; set; }
        public DateTimeOffset LatestAt { get; set; } = startedAt;
        public WalletTransition Stage { get; set; } = stage;
        public int? CandidateEntity { get; set; }
        public bool Resetting { get; set; }
    }

    private Held<WalletContinuity>? _walletContinuity;
    private GameMessageStream? _abyssPointTransport;

    private GameMessageStream? AbyssPointTransport(string stream) =>
        Capture.TransportOf(stream);

    private void RevokeWalletContinuity() => _walletContinuity = null;

    /// <summary>Unlike other held values a balance also ends with any receipt that is out of order or ahead of the clock.</summary>
    private WalletContinuity? OpenWallets(Held<WalletContinuity>? held, string stream, DateTimeOffset at) =>
        Running && held?.For(stream, at) is { } continuity && at >= continuity.LatestAt && at <= DateTimeOffset.UtcNow ? continuity : null;

    private void ExpireWalletContinuity(string stream, DateTimeOffset at)
    {
        if (_walletContinuity?.Stream == stream && OpenWallets(_walletContinuity, stream, at) is null) RevokeWalletContinuity();
    }

    private Held<WalletContinuity>? CaptureWalletContinuity(string stream, DateTimeOffset at, WalletTransition stage)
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
        var continuity = new WalletContinuity(own.Identity, at, stage)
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
        return _walletContinuity = _worldChange.Hold(stream, at, continuity);
    }

    private Held<WalletContinuity>? BeginWalletCandidate(string stream, OwnEntryCandidate? candidate, DateTimeOffset at)
    {
        if (candidate is null || _walletContinuity is not null || _ownCharacter is not { } own
            || candidate.CharacterId != own.Identity.CharacterId)
        {
            RevokeWalletContinuity();
            return null;
        }
        var continuity = CaptureWalletContinuity(stream, at, WalletTransition.Candidate);
        if (continuity?.Value is { } wallets) wallets.CandidateEntity = candidate.EntityKey;
        return continuity;
    }

    private Held<WalletContinuity>? PrepareWalletContinuity(string stream, DateTimeOffset at)
    {
        if (_walletContinuity is not { } held)
            return CaptureWalletContinuity(stream, at, WalletTransition.Prepared);
        if (OpenWallets(held, stream, at) is not { Resetting: false, Stage: WalletTransition.Candidate } continuity
            || _entryCandidate?.On(stream) is not { Prepared: false } candidate
            || candidate.CharacterId != continuity.Identity.CharacterId || candidate.EntityKey != continuity.CandidateEntity)
        {
            RevokeWalletContinuity();
            return null;
        }
        continuity.Stage = WalletTransition.Prepared;
        continuity.LatestAt = at;
        return held;
    }

    private Held<WalletContinuity>? BeginWalletRebind(string stream, OwnCharacterIdentity identity, DateTimeOffset at)
    {
        var held = _walletContinuity ?? CaptureWalletContinuity(stream, at, WalletTransition.Rebinding);
        if (held is null) return null;
        if (OpenWallets(held, stream, at) is not { Resetting: false } continuity
            || continuity.Identity.CharacterId != identity.CharacterId || continuity.Identity.ServerId != identity.ServerId
            || continuity.Stage == WalletTransition.Candidate
            || continuity.Stage == WalletTransition.Rebinding && _ownCharacter is null
            || continuity.CandidateEntity is { } entity && (identity.EntityKey != entity
                || _entryCandidate?.On(stream) is not { Prepared: true }))
        {
            RevokeWalletContinuity();
            return null;
        }
        continuity.Stage = WalletTransition.Rebinding;
        continuity.LatestAt = at;
        return held;
    }

    private void BindWalletContinuity(Held<WalletContinuity>? held, string stream, DateTimeOffset at)
    {
        if (held is null || !ReferenceEquals(_walletContinuity, held)) return;
        // Consume before any later service callback. Rebinding is not an acquisition fact.
        RevokeWalletContinuity();
        if (OpenWallets(held, stream, at) is not { } continuity || _ownCharacter is not { } own
            || continuity.Identity.CharacterId != own.Identity.CharacterId || continuity.Identity.ServerId != own.Identity.ServerId)
            return;
        if (continuity.AbyssPoints is { } points)
        {
            _abyssWallet = points.Wallet;
            _abyssCharacter = own;
            _abyssAt = points.FactAt;
            _abyssPointCaptureGeneration = Capture.Generation;
            _abyssPointTransport = AbyssPointTransport(stream);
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

    private static void CompleteWalletTransitionReset(Held<WalletContinuity>? held)
    {
        if (held?.Value is { } continuity) continuity.Resetting = false;
    }

    private void ObserveSuspendedInventory(string stream, ushort opcode, byte[] message, DateTimeOffset at)
    {
        if (_walletContinuity?.Stream != stream) return;
        if (OpenWallets(_walletContinuity, stream, at) is not { } continuity || opcode == 0x5611)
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
