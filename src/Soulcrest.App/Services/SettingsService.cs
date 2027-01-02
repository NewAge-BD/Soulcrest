using Soulcrest.App.Overlay;

namespace Soulcrest.App.Services;

public sealed class SettingsService
{
    internal readonly object _gate = new();
    private long _networkTrackingRevision;
    private string? _appThemeSaveError;
    /// <summary>Anonymous failure type from the last failed app-theme save; no paths or exception messages.</summary>
    public string? AppThemeSaveError { get { lock (_gate) return _appThemeSaveError; } }
    /// <summary>In-memory switch revision; rapid round trips must still revoke old visual work.</summary>
    public long NetworkTrackingRevision => Interlocked.Read(ref _networkTrackingRevision);
    public SettingsService()
    {
        var existed = File.Exists(AppPaths.SettingsFile);
        Current = JsonFile.Load<AppSettings>(AppPaths.SettingsFile);
        SettingsRules.Upgrade(Current, existed);
        SettingsRules.Normalize(Current);
        UiText.Language = Current.UiLanguage;
    }

    public AppSettings Current { get; }

    public event Action? Changed;

    /// <summary>Publish a main-window theme only after its atomic save succeeds.</summary>
    public void SetAppTheme(string? theme)
    {
        bool changed;
        lock (_gate)
        {
            try { changed = StoreLocked(() => Current.AppTheme, value => Current.AppTheme = value, AppThemeDefinition.NormalizeId(theme)); }
            catch (Exception error)
            {
                _appThemeSaveError = error.GetType().Name;
                throw;
            }
            if (!changed) return;
            _appThemeSaveError = null;
        }
        Changed?.Invoke();
    }

    public void SetOverlayTheme(string? theme) => SetOption(
        () => Current.OverlayTheme, value => Current.OverlayTheme = value, OverlayThemeDefinition.NormalizeId(theme));

    /// <summary>Only the achievement display duration changes; a failed save retains the previous value.</summary>
    public void SetAchievementOverlayDisplaySeconds(int seconds) => SetOption(
        () => Current.AchievementOverlayDisplaySeconds, value => Current.AchievementOverlayDisplaySeconds = value,
        SettingsRules.DisplaySeconds(seconds));
    public void SetLifeskillTrackingEnabled(bool enabled) => SetOption(
        () => Current.LifeskillTrackingEnabled, value => Current.LifeskillTrackingEnabled = value, enabled);
    public void SetMonsterLootTrackingEnabled(bool enabled) => SetOption(
        () => Current.MonsterLootTrackingEnabled, value => Current.MonsterLootTrackingEnabled = value, enabled);
    public void SetLootDropAlertsEnabled(bool enabled) => SetOption(
        () => Current.LootDropAlertsEnabled, value => Current.LootDropAlertsEnabled = value, enabled);
    public void SetLootTrackerSmallSessionItemThreshold(long threshold) => SetOption(
        () => Current.LootTrackerSmallSessionItemThreshold, value => Current.LootTrackerSmallSessionItemThreshold = value,
        LootRetentionPolicy.NormalizeItemThreshold(threshold));
    public void SetLootTrackerMinimumSessionMinutes(int minutes) => SetOption(
        () => Current.LootTrackerMinimumSessionMinutes, value => Current.LootTrackerMinimumSessionMinutes = value,
        LootRetentionPolicy.NormalizeMinimumMinutes(minutes));
    public void SetLootTrackerMaximumSessions(int sessions) => SetOption(
        () => Current.LootTrackerMaximumSessions, value => Current.LootTrackerMaximumSessions = value,
        LootRetentionPolicy.NormalizeMaximumSessions(sessions));

    public void SetLootTab(LootTabFilter filter) => SetOption(
        () => Current.LootTab, value => Current.LootTab = value, LootTabFilter.Normalize(filter));

    /// <summary>Cleanup must not observe a candidate value before its settings transaction commits or rolls back.</summary>
    public LootRetentionPolicy GetLootRetention()
    {
        lock (_gate) return new(LootRetentionPolicy.NormalizeItemThreshold(Current.LootTrackerSmallSessionItemThreshold),
            LootRetentionPolicy.NormalizeMinimumMinutes(Current.LootTrackerMinimumSessionMinutes),
            LootRetentionPolicy.NormalizeMaximumSessions(Current.LootTrackerMaximumSessions));
    }

    public void SetAbyssTrackingEnabled(bool enabled) => SetOption(
        () => Current.AbyssTrackingEnabled, value => Current.AbyssTrackingEnabled = value, enabled);
    public void SetAbyssRankReducedMotion(bool enabled) => SetOption(
        () => Current.AbyssRankReducedMotion, value => Current.AbyssRankReducedMotion = value, enabled);
    public void SetAbyssRankSoundEnabled(bool enabled) => SetOption(
        () => Current.AbyssRankSoundEnabled, value => Current.AbyssRankSoundEnabled = value, enabled);
    public void SetAbyssRankSoundVolume(double volume) => SetOption(
        () => Current.AbyssRankSoundVolume, value => Current.AbyssRankSoundVolume = value, SettingsRules.Volume(volume));
    public void SetAbyssKillFeedEnabled(bool enabled) => SetOption(
        () => Current.AbyssKillFeedEnabled, value => Current.AbyssKillFeedEnabled = value, enabled);
    public void SetAbyssKillFeedShowKills(bool enabled) => SetOption(
        () => Current.AbyssKillFeedShowKills, value => Current.AbyssKillFeedShowKills = value, enabled);
    public void SetAbyssKillFeedShowDeaths(bool enabled) => SetOption(
        () => Current.AbyssKillFeedShowDeaths, value => Current.AbyssKillFeedShowDeaths = value, enabled);
    public void SetAbyssKillFeedShowAssists(bool enabled) => SetOption(
        () => Current.AbyssKillFeedShowAssists, value => Current.AbyssKillFeedShowAssists = value, enabled);
    public void SetHideShopWings(bool enabled) => SetOption(
        () => Current.HideShopWings, value => Current.HideShopWings = value, enabled);
    public void SetWingSort(string sort) => SetOption(
        () => Current.WingSort, value => Current.WingSort = value, sort);
    public void SetLootDropSoundEnabled(bool enabled) => SetOption(
        () => Current.LootDropSoundEnabled, value => Current.LootDropSoundEnabled = value, enabled);
    public void SetLootDropAnimationsEnabled(bool enabled) => SetOption(
        () => Current.LootDropAnimationsEnabled, value => Current.LootDropAnimationsEnabled = value, enabled);
    public void SetLootDropSoundVolume(double volume) => SetOption(
        () => Current.LootDropSoundVolume, value => Current.LootDropSoundVolume = value, SettingsRules.Volume(volume));

    public DropRarityAlertSettings GetLootDropRarityAlert(LootItemRarity rarity)
    {
        if (!DropRarityAlertSettings.Supports(rarity)) throw new ArgumentOutOfRangeException(nameof(rarity));
        lock (_gate) return DropRarityAlertSettings.Normalize(Current.LootDropRarityAlerts.GetValueOrDefault(rarity));
    }

    public void SetLootDropRarityAlert(LootItemRarity rarity, DropRarityAlertSettings settings)
    {
        if (!DropRarityAlertSettings.Supports(rarity)) throw new ArgumentOutOfRangeException(nameof(rarity));
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = DropRarityAlertSettings.Normalize(settings);
        lock (_gate)
        {
            if (Current.LootDropRarityAlerts.TryGetValue(rarity, out var existing) && existing == normalized) return;
            StoreLocked(() => Current.LootDropRarityAlerts, alerts => Current.LootDropRarityAlerts = alerts,
                new(Current.LootDropRarityAlerts) { [rarity] = normalized });
        }
        Changed?.Invoke();
    }

    internal void SetOption<T>(Func<T> read, Action<T> write, T value)
    {
        lock (_gate)
            if (!StoreLocked(read, write, value)) return;
        Changed?.Invoke();
    }

    /// <summary>Publishes a value only once it is on disk; a failed save keeps the previous one. False when nothing changed.</summary>
    private bool StoreLocked<T>(Func<T> read, Action<T> write, T value)
    {
        var previous = read();
        if (EqualityComparer<T>.Default.Equals(previous, value)) return false;
        write(value);
        try { JsonFile.Save(AppPaths.SettingsFile, Current); }
        catch { write(previous); throw; }
        return true;
    }

    private bool StoreMarketProfileLocked(string profileId, ExchangeMarketProfileSettings value) => StoreLocked(
        () => Current.ExchangeMarketProfiles, profiles => Current.ExchangeMarketProfiles = profiles,
        new(Current.ExchangeMarketProfiles, StringComparer.Ordinal) { [profileId] = value });

    public ExchangeMarketProfileSettings GetExchangeMarketProfile(string? profileId)
    {
        lock (_gate)
            return profileId is not null && Current.ExchangeMarketProfiles.TryGetValue(profileId, out var value)
                ? ExchangeMarketProfileSettings.Normalize(value) : new();
    }

    /// <summary>Automatic prices never use an old server while the newly qualified own server is still being assigned.</summary>
    internal ExchangeMarketProfileSettings GetExchangeMarketProfileForOwnServer(string? profileId, int? observedServerId)
    {
        var model = GetExchangeMarketProfile(profileId);
        return model.AutomaticServerSelection && (observedServerId is not > 0 || model.GameServerKey != observedServerId)
            ? model with { Region = null, Faction = null, ServerId = null, GameServerKey = null } : model;
    }

    public void SetExchangeMarketProfile(string profileId, ExchangeMarketProfileSettings value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!ExchangeMarketProfileSettings.IsProfileId(profileId)) throw new ArgumentException("A local profile GUID is required.", nameof(profileId));
        if (!value.HasValidFees) throw new ArgumentOutOfRangeException(nameof(value), "Fee percentages must be between zero and 100 in total.");
        value = ExchangeMarketProfileSettings.Normalize(value);
        lock (_gate)
        {
            if (Current.ExchangeMarketProfiles.TryGetValue(profileId, out var old) && old == value) return;
            StoreMarketProfileLocked(profileId, value);
        }
        Changed?.Invoke();
    }

    public void SetExchangeMarketFees(string profileId, decimal salesTaxPercent, decimal registrationFeePercent)
    {
        if (!ExchangeMarketProfileSettings.IsProfileId(profileId)) throw new ArgumentException("A local profile GUID is required.", nameof(profileId));
        if (!(new ExchangeMarketProfileSettings { SalesTaxPercent = salesTaxPercent, RegistrationFeePercent = registrationFeePercent }).HasValidFees)
            throw new ArgumentOutOfRangeException(nameof(salesTaxPercent), "Fee percentages must be between zero and 100 in total.");
        lock (_gate)
        {
            var current = Current.ExchangeMarketProfiles.TryGetValue(profileId, out var saved)
                ? ExchangeMarketProfileSettings.Normalize(saved) : new();
            var next = current with { SalesTaxPercent = salesTaxPercent, RegistrationFeePercent = registrationFeePercent };
            if (next == current) return;
            StoreMarketProfileLocked(profileId, next);
        }
        Changed?.Invoke();
    }

    /// <summary>Updates only an authorized automatic market selection; concurrent fees and manual choices win.</summary>
    internal bool TrySetDetectedExchangeMarketProfile(string profileId, ExchangeMarketServer? server, Func<bool> stillCurrent)
    {
        if (!ExchangeMarketProfileSettings.IsProfileId(profileId)) return false;
        var selection = new ExchangeMarketProfileSettings { Region = server?.Region, Faction = server?.Faction, ServerId = server?.ServerId, GameServerKey = server?.GameServerKey };
        if (server is not null && (!selection.HasServerSelection || selection.GameServerKey is not > 0)) return false;
        var changed = false;
        lock (_gate)
        {
            var current = Current.ExchangeMarketProfiles.TryGetValue(profileId, out var saved)
                ? ExchangeMarketProfileSettings.Normalize(saved) : new();
            if (!Current.OnlineMarketPricesEnabled || !current.AutomaticServerSelection || !stillCurrent()) return false;
            var next = current with { Region = selection.Region, Faction = selection.Faction, ServerId = selection.ServerId, GameServerKey = selection.GameServerKey, AutoDetectServer = true };
            if (next == current) return true;
            StoreMarketProfileLocked(profileId, next);
            changed = true;
        }
        if (changed) Changed?.Invoke();
        return true;
    }

    public void Update(Action<AppSettings> change)
    {
        lock (_gate)
        {
            var networkEnabled = Current.LootTrackingEnabled;
            change(Current);
            if (networkEnabled != Current.LootTrackingEnabled) Interlocked.Increment(ref _networkTrackingRevision);
            SettingsRules.Normalize(Current);
            UiText.Language = Current.UiLanguage;
            JsonFile.Save(AppPaths.SettingsFile, Current);
        }
        Changed?.Invoke();
    }
}
