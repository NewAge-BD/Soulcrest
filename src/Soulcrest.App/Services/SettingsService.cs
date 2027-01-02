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

    /// <summary>Also remembers a failed save for the diagnostics.</summary>
    public void SetAppTheme(string? theme)
    {
        bool changed;
        lock (_gate)
        {
            try { changed = SetLocked(s => s.AppTheme, (s, value) => s.AppTheme = value, AppThemeDefinition.NormalizeId(theme)); }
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
        s => s.OverlayTheme, (s, value) => s.OverlayTheme = value, OverlayThemeDefinition.NormalizeId(theme));

    public void SetAchievementOverlayDisplaySeconds(int seconds) => SetOption(
        s => s.AchievementOverlayDisplaySeconds, (s, value) => s.AchievementOverlayDisplaySeconds = value,
        SettingsRules.DisplaySeconds(seconds));
    public void SetLifeskillTrackingEnabled(bool enabled) => SetOption(
        s => s.LifeskillTrackingEnabled, (s, value) => s.LifeskillTrackingEnabled = value, enabled);
    public void SetMonsterLootTrackingEnabled(bool enabled) => SetOption(
        s => s.MonsterLootTrackingEnabled, (s, value) => s.MonsterLootTrackingEnabled = value, enabled);
    public void SetLootDropAlertsEnabled(bool enabled) => SetOption(
        s => s.LootDropAlertsEnabled, (s, value) => s.LootDropAlertsEnabled = value, enabled);
    public void SetLootTrackerSmallSessionItemThreshold(long threshold) => SetOption(
        s => s.LootTrackerSmallSessionItemThreshold, (s, value) => s.LootTrackerSmallSessionItemThreshold = value,
        LootRetentionPolicy.NormalizeItemThreshold(threshold));
    public void SetLootTrackerMinimumSessionMinutes(int minutes) => SetOption(
        s => s.LootTrackerMinimumSessionMinutes, (s, value) => s.LootTrackerMinimumSessionMinutes = value,
        LootRetentionPolicy.NormalizeMinimumMinutes(minutes));

    public void SetLootTab(LootTabFilter filter) => SetOption(
        s => s.LootTab, (s, value) => s.LootTab = value, LootTabFilter.Normalize(filter));
    public void SetLootListedSessions(int sessions) => Update(s => s.LootTab = LootTabFilter.Normalize(s.LootTab with { ListedSessions = sessions }));

    /// <summary>Both limits of the same moment.</summary>
    public LootRetentionPolicy GetLootRetention()
    {
        lock (_gate) return new(LootRetentionPolicy.NormalizeItemThreshold(Current.LootTrackerSmallSessionItemThreshold),
            LootRetentionPolicy.NormalizeMinimumMinutes(Current.LootTrackerMinimumSessionMinutes));
    }

    public void SetAbyssTrackingEnabled(bool enabled) => SetOption(
        s => s.AbyssTrackingEnabled, (s, value) => s.AbyssTrackingEnabled = value, enabled);
    public void SetAbyssRankReducedMotion(bool enabled) => SetOption(
        s => s.AbyssRankReducedMotion, (s, value) => s.AbyssRankReducedMotion = value, enabled);
    public void SetAbyssRankSoundEnabled(bool enabled) => SetOption(
        s => s.AbyssRankSoundEnabled, (s, value) => s.AbyssRankSoundEnabled = value, enabled);
    public void SetAbyssRankSoundVolume(double volume) => SetOption(
        s => s.AbyssRankSoundVolume, (s, value) => s.AbyssRankSoundVolume = value, SettingsRules.Volume(volume));
    public void SetAbyssKillFeedEnabled(bool enabled) => SetOption(
        s => s.AbyssKillFeedEnabled, (s, value) => s.AbyssKillFeedEnabled = value, enabled);
    public void SetAbyssKillFeedShowKills(bool enabled) => SetOption(
        s => s.AbyssKillFeedShowKills, (s, value) => s.AbyssKillFeedShowKills = value, enabled);
    public void SetAbyssKillFeedShowDeaths(bool enabled) => SetOption(
        s => s.AbyssKillFeedShowDeaths, (s, value) => s.AbyssKillFeedShowDeaths = value, enabled);
    public void SetAbyssKillFeedShowAssists(bool enabled) => SetOption(
        s => s.AbyssKillFeedShowAssists, (s, value) => s.AbyssKillFeedShowAssists = value, enabled);
    public void SetHideShopWings(bool enabled) => SetOption(
        s => s.HideShopWings, (s, value) => s.HideShopWings = value, enabled);
    public void SetWingSort(string sort) => SetOption(
        s => s.WingSort, (s, value) => s.WingSort = value, sort);
    public void SetLootDropSoundEnabled(bool enabled) => SetOption(
        s => s.LootDropSoundEnabled, (s, value) => s.LootDropSoundEnabled = value, enabled);
    public void SetLootDropAnimationsEnabled(bool enabled) => SetOption(
        s => s.LootDropAnimationsEnabled, (s, value) => s.LootDropAnimationsEnabled = value, enabled);
    public void SetLootDropSoundVolume(double volume) => SetOption(
        s => s.LootDropSoundVolume, (s, value) => s.LootDropSoundVolume = value, SettingsRules.Volume(volume));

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
            SaveLocked(s => s.LootDropRarityAlerts = new(s.LootDropRarityAlerts) { [rarity] = normalized });
        }
        Changed?.Invoke();
    }

    /// <summary>Changes one value. Nothing is saved or announced when it is the same as before.</summary>
    internal void SetOption<T>(Func<AppSettings, T> read, Action<AppSettings, T> write, T value)
    {
        lock (_gate)
            if (!SetLocked(read, write, value)) return;
        Changed?.Invoke();
    }

    private bool SetLocked<T>(Func<AppSettings, T> read, Action<AppSettings, T> write, T value)
    {
        if (EqualityComparer<T>.Default.Equals(read(Current), value)) return false;
        SaveLocked(s => write(s, value));
        return true;
    }

    private void SaveMarketProfileLocked(string profileId, ExchangeMarketProfileSettings value) => SaveLocked(s =>
        s.ExchangeMarketProfiles = new(s.ExchangeMarketProfiles, StringComparer.Ordinal) { [profileId] = value });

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
            SaveMarketProfileLocked(profileId, value);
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
            SaveMarketProfileLocked(profileId, next);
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
            SaveMarketProfileLocked(profileId, next);
            changed = true;
        }
        if (changed) Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Changes any values together. They count once they are on disk; when saving fails, everything stays as it was and the
    /// caller gets the exception. The change runs on a copy that shares its lists with <see cref="Current"/>, so it
    /// replaces a list or dictionary and never edits one.
    /// </summary>
    public void Update(Action<AppSettings> change)
    {
        lock (_gate)
            SaveLocked(s => { change(s); SettingsRules.Normalize(s); });
        Changed?.Invoke();
    }

    private void SaveLocked(Action<AppSettings> change)
    {
        var next = Current.Copy();
        change(next);
        JsonFile.Save(AppPaths.SettingsFile, next);
        var tracking = Current.LootTrackingEnabled;
        Current.TakeOver(next);
        if (tracking != Current.LootTrackingEnabled) Interlocked.Increment(ref _networkTrackingRevision);
        UiText.Language = Current.UiLanguage;
    }
}
