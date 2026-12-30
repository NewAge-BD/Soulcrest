using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
using Soulcrest.App.Components;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Soulcrest.Core.Daevanion;

namespace Soulcrest.App;

public sealed class MainForm : Form
{
    public const string MapDataHost = "mapdata.soulcrest";
    private readonly OverlayHotkeyService _hotkeys;
    private readonly DiagnosticOverlayRuntime _diagnosticOverlayRuntime = new();

    private readonly ServiceProvider _services;
    private readonly PetOverlayForm _overlay;
    private readonly OverlayLegacyAudioCoordinator _overlayAudio;
    private readonly AbyssRankSoundPlayer _abyssRankSounds;
    private readonly RareDropAlertService _dropAlerts;
    private readonly BossOverlayForm _bossOverlay;
    private readonly AlertsOverlayForm _alertsOverlay;
    private readonly EventTimelineOverlayForm _eventTimelineOverlay;
    private readonly AlertNotificationsForm _alertNotifications;
    private readonly AlertSoundPlayer _alertSounds;
    private readonly AlertSoundDelivery _alertSoundDelivery;
    private readonly AlertsService _alerts;
    private readonly LevelingOverlayForm _levelingOverlay;
    private readonly RouteOverlayForm _routeOverlay;
    private readonly MerchantOverlayForm _merchantOverlay;
    private readonly ArcanaOverlayForm _arcanaOverlay;
    private StigmaLevelRecorder? _stigmaLevels;
    private readonly SoulBindingOverlayForm _soulBindingOverlay;
    private readonly DaevanionOverlayForm _daevanionOverlay;
    private readonly SettingsService _settings;
    private readonly AppThemeRuntime _appThemes;
    private Microsoft.Web.WebView2.WinForms.WebView2? _themeBrowser;
    private bool _themePageReady, _themeApplying;
    private nint _appThemeHandle;
    private readonly OverlayPlacementService _placement;
    private OverlayPlacementForm? _placementWindow;
    private bool _placementPresented, _placementTransition, _waitingPlacementShutdown;
    private readonly TrackerService _tracker;
    private readonly Network.NetworkLootService _achievementSource;
    private readonly AchievementStateService _achievementState;
    private readonly AchievementOverlayForm _achievementOverlay;
    private readonly UnifiedLootTrackerService _lootSessions;
    private readonly GenusInsightOverlayForm _genusInsightOverlay;
    private readonly MapTrackingService _map;
    private readonly WorldContextService _worldContext;
    private readonly Capture.GameCaptureService _gameCapture;
    private IDisposable? _watchdog;
    private readonly System.Windows.Forms.Timer _overlayInteractionTimer = new() { Interval = 25 };
    private bool _closing;
    private bool _cleanupStarted;
    private bool _trackingStopped;
    private bool _overlayKeyboardStarted;
    private bool _overlaysStarted;
    private bool? _lastAlt, _lastShift;
    private bool _lootContextSuppressed;
    private int _contextUpdatePending;
    private long _foregroundCheckedAt;
    private bool _gameInForeground, _gameWindowAvailable;
    private Rectangle? _editorGameBounds;
    private OverlayEditorLiveHostCoordinator? _editorLive;
    private Soulcrest.App.OverlayEditorKit.OverlayEditorLiveContext _editorContext = new(false, false, false, null, new());

    public IServiceProvider Services => _services;

    // Assigned before the base constructor can report a size.
    private readonly MainWindowVisibility _mainWindow = new();

    public MainForm()
    {
        Text = (AppPaths.IsTestBuild ? "[TEST] " : "") + $"Soulcrest – Aion 2 Pet-Begleiter (Tester {AppPaths.Version})";
        Size = new Size(1500, 950);
        MinimumSize = new Size(1000, 640);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(14, 17, 23);
        var icon = Path.Combine(AppContext.BaseDirectory, "wwwroot", "soulcrest.ico");
        if (File.Exists(icon))
            Icon = new Icon(icon);

        RouteFile.EnsureDefaultLibrary(AppPaths.RoutesFile, AppPaths.LegacyRoutesFile);

        var services = new ServiceCollection();
        services.AddWindowsFormsBlazorWebView();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<AppThemeRuntime>();
        services.AddSingleton(_mainWindow);
        services.AddSingleton<OverlayHotkeyService>();
        services.AddSingleton(_diagnosticOverlayRuntime);
        services.AddSingleton<OverlayPlacementService>();
        services.AddSingleton<OverlayPreviewRenderer>();
        services.AddSingleton<Soulcrest.App.OverlayEditorKit.IOverlayEditorBitmapRenderer, Soulcrest.App.OverlayEditorKit.OverlayEditorBitmapRenderer>();
        services.AddSingleton<Soulcrest.App.OverlayEditorKit.IOverlayEditorLiveRenderer, Soulcrest.App.OverlayEditorKit.OverlayEditorLiveRenderer>();
        services.AddSingleton<Capture.GameCaptureService>();
        services.AddSingleton<ProgressService>();
        services.AddSingleton<PetDungeonMapService>();
        services.AddSingleton<WorldContextService>();
        services.AddSingleton<Network.NetworkLootService>();
        services.AddSingleton<Network.INetworkLootSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton<Network.INetworkGenusInsightSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton<Network.INetworkMerchantSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton<Network.INetworkGatheringSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton<Network.INetworkKinaSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton<Network.INetworkFarmSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton<Network.INetworkAbyssSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton<Network.INetworkAbyssCombatSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton<Network.INetworkSkillSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton<Network.INetworkCharacterCombatSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton<Network.INetworkPantheonSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton<MerchantService>();
        services.AddSingleton<DaevanionService>();
        services.AddSingleton<OwnSkillStateService>();
        services.AddSingleton<CharacterCombatStateService>();
        services.AddSingleton<CraftingProficiencyStore>();
        services.AddSingleton<CraftingProficiencyStateService>();
        services.AddSingleton<CraftingScenarioStore>();
        services.AddSingleton<PantheonStateService>();
        services.AddSingleton(new PantheonPlanService(Path.Combine(AppPaths.DataDirectory, "pantheon-planner.json"), background: true));
        services.AddSingleton<DaevanionBoardEditService>();
        services.AddSingleton(new DaevanionBoardPlanner(Path.Combine(AppPaths.DataDirectory, "daevanion-board-planner.json")));
        services.AddSingleton(sp => new DaevanionBoardMemory(sp.GetRequiredService<CharacterCombatStateService>(),
            sp.GetRequiredService<Network.INetworkCharacterCombatSource>(), Path.Combine(AppPaths.DataDirectory, "daevanion-boards.json")));
        services.AddSingleton(sp => new DaevanionNodeScoreService(sp.GetRequiredService<CharacterCombatStateService>(),
            sp.GetRequiredService<Network.INetworkCharacterCombatSource>(), Path.Combine(AppPaths.DataDirectory, "daevanion-node-scores.json")));
        services.AddSingleton(sp => new DaevanionDistributionService(sp.GetRequiredService<CharacterCombatStateService>(),
            sp.GetRequiredService<Network.INetworkCharacterCombatSource>(), Path.Combine(AppPaths.DataDirectory, "daevanion-distribution.json")));
        services.AddSingleton<Network.INetworkAchievementSource>(sp => sp.GetRequiredService<Network.NetworkLootService>());
        services.AddSingleton(_ => new AchievementStateStore(Path.Combine(AppPaths.DataDirectory, "achievements")));
        services.AddSingleton<AchievementStateService>();
        services.AddSingleton<IAchievementTrackerSource>(sp => sp.GetRequiredService<AchievementStateService>());
        services.AddSingleton(sp => new AchievementFavoriteService(Path.Combine(AppPaths.DataDirectory, "achievements", "favorites"),
            sp.GetRequiredService<ExplorationService>()));
        services.AddSingleton<AchievementTrackerService>();
        services.AddSingleton<IDaevanionOptimizer, DaevanionOptimizer>();
        services.AddSingleton<DaevanionPlanService>();
        services.AddSingleton<TrackerService>();
        services.AddSingleton<ExplorationService>();
        services.AddSingleton<MapTrackingService>();
        services.AddSingleton<MapTargetsService>();
        services.AddSingleton(_ => new UnifiedLootLegacyHistory(Path.Combine(AppPaths.DataDirectory, "loot-tracker")));
        services.AddSingleton(sp => new UnifiedLootTrackerService(sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<Network.INetworkFarmSource>(), sp.GetRequiredService<Network.INetworkKinaSource>(),
            sp.GetRequiredService<Network.INetworkGatheringSource>(), sp.GetRequiredService<Network.INetworkAbyssSource>(),
            sp.GetRequiredService<ExplorationService>(), sp.GetRequiredService<WorldContextService>(),
            sp.GetRequiredService<MapTrackingService>(), sp.GetRequiredService<ProgressService>(),
            combat: sp.GetRequiredService<Network.INetworkAbyssCombatSource>(),
            deleteLegacy: sp.GetRequiredService<UnifiedLootLegacyHistory>().Delete,
            readLegacyHistory: sp.GetRequiredService<UnifiedLootLegacyHistory>().ReadSessions));
        services.AddSingleton<ICommittedLootFactSource>(sp => sp.GetRequiredService<UnifiedLootTrackerService>());
        services.AddSingleton(sp => new AbyssProgressService(sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<Network.INetworkAbyssSource>(), sp.GetRequiredService<ExplorationService>(),
            sp.GetRequiredService<WorldContextService>()));
        services.AddSingleton<AbyssKillFeedService>();
        services.AddSingleton(sp => new AbyssRankOverlaySource(sp.GetRequiredService<UnifiedLootTrackerService>(),
            sp.GetRequiredService<AbyssProgressService>(), sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<WorldContextService>(), sp.GetRequiredService<AbyssKillFeedService>()));
        services.AddSingleton<IExchangeMarketClient>(_ => new ExchangeMarketApiClient());
        services.AddSingleton(_ => new ExchangeMarketCache(TimeProvider.System,
            Path.Combine(AppPaths.DataDirectory, "cache", "exchange-market")));
        services.AddSingleton<ExchangeLootValuationService>();
        services.AddSingleton<ExchangeMarketAutoSelectionService>();
        services.AddSingleton(sp => new AbyssRankSoundPlayer(() =>
        {
            var settings = sp.GetRequiredService<SettingsService>().Current;
            return new(settings.AbyssRankSoundEnabled, settings.AbyssRankSoundVolume);
        }));
        services.AddSingleton<IAbyssRankOverlaySource>(sp => sp.GetRequiredService<AbyssRankOverlaySource>());
        services.AddSingleton(sp => new RareDropAlertService(sp.GetRequiredService<UnifiedLootTrackerService>(), () =>
        {
            var settings = sp.GetRequiredService<SettingsService>().Current;
            return new(settings.LootDropAlertsEnabled, settings.LootDropSoundEnabled,
                settings.LootDropAnimationsEnabled, settings.LootDropSoundVolume)
                { RarityAlerts = settings.LootDropRarityAlerts };
        }));
        services.AddSingleton<BossRushService>();
        services.AddSingleton<AlertsService>();
        services.AddSingleton<AlertSoundPlayer>();
        services.AddSingleton<FarmedTargetCleaner>();
        services.AddSingleton<NavigationArrivalService>();
        services.AddSingleton<CharacterDetectionService>();
        services.AddSingleton(sp => new DiagnosticsService(sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<Capture.GameCaptureService>(), sp.GetRequiredService<TrackerService>(),
            sp.GetRequiredService<MapTrackingService>(), sp.GetRequiredService<Network.NetworkLootService>(),
            DiagnosticContributors.Create(sp.GetRequiredService<DiagnosticServiceRegistry>())));
        services.AddSingleton<UpdateService>();
        services.AddSingleton(sp => new ArcanaDraft(Path.Combine(AppPaths.DataDirectory, "skill-planner.json"),
            Path.Combine(AppPaths.DataDirectory, "arcana-drafts.json")) {
            WornCards = sp.GetRequiredService<ExplorationService>().WornArcana,
            WornSets = sp.GetRequiredService<ExplorationService>().WornArcanaSets,
            Loadouts = sp.GetRequiredService<ExplorationService>().SavedArcanaLoadouts,
            LiveEquipmentOf = sp.GetRequiredService<ExplorationService>().OwnLiveEquipment
        });
        services.AddSingleton<UiState>();
        services.AddSingleton<Soulcrest.App.OverlayEditorKit.IOverlayService>(_ => new Soulcrest.App.OverlayEditorKit.OverlayService());
        services.AddSingleton<OverlayEditorMarketService>();
        services.AddSingleton<CombatWingPriceService>();
        services.AddSingleton<GenusMenuObservationService>();
        services.AddSingleton<GenusInsightFavoriteService>();
        services.AddSingleton<GenusInsightStateService>();
        services.AddSingleton<Soulcrest.App.OverlayEditorKit.IOverlayEditorPresentationSource, Soulcrest.App.OverlayEditorKit.OverlayEditorPresentationSource>();
        // User request 2026-11-09: diagnostics observes only services created by normal product flows.
        var diagnosticServices = new DiagnosticServiceRegistry();
        services.AddSingleton(diagnosticServices);
        diagnosticServices.ObserveSingletons(services);
        _services = services.BuildServiceProvider();
        _settings = _services.GetRequiredService<SettingsService>();
        _appThemes = _services.GetRequiredService<AppThemeRuntime>();
        UpdateAppTheme();
        _settings.Changed += UpdateAppTheme;
        // User request 2026-11-09: attach automatic audio before controls and native handles are initialized.
        _alerts = _services.GetRequiredService<AlertsService>();
        _alertSounds = _services.GetRequiredService<AlertSoundPlayer>();
        _alertSoundDelivery = new(_alerts, _alertSounds);
        _hotkeys = _services.GetRequiredService<OverlayHotkeyService>();
        _hotkeys.Invoked += ExecuteOverlayHotkey;
        UpdateLanguage();
        _settings.Changed += UpdateLanguage;
        _tracker = _services.GetRequiredService<TrackerService>();
        _worldContext = _services.GetRequiredService<WorldContextService>();
        _worldContext.Changed += ScheduleOverlayContext;
        _map = _services.GetRequiredService<MapTrackingService>();
        _gameCapture = _services.GetRequiredService<Capture.GameCaptureService>();
        var progress = _services.GetRequiredService<ProgressService>();
        _merchantOverlay = new MerchantOverlayForm(_services.GetRequiredService<MerchantService>(), _settings, _gameCapture);
        _arcanaOverlay = new ArcanaOverlayForm(_gameCapture, _services.GetRequiredService<Network.NetworkLootService>(),
            _services.GetRequiredService<ArcanaDraft>(), _settings,
            own => _services.GetRequiredService<ExplorationService>().TryGetBoundCharacter(own)?.ProfileId);
        _soulBindingOverlay = new SoulBindingOverlayForm(_gameCapture, _services.GetRequiredService<Network.NetworkLootService>(),
            _services.GetRequiredService<ArcanaDraft>(), _settings,
            own => _services.GetRequiredService<ExplorationService>().TryGetBoundCharacter(own)?.ProfileId,
            (profile, job) => _services.GetRequiredService<ExplorationService>().SavedGear(profile) is { Items: { } items } gear
                && gear.ClassId == job ? items : []);
        _services.GetRequiredService<DaevanionBoardMemory>();
        _services.GetRequiredService<DaevanionNodeScoreService>(); // Records measured nodes; no view shows them.
        _services.GetRequiredService<DaevanionDistributionService>().FollowLive(_services.GetRequiredService<DaevanionBoardPlanner>());
        _daevanionOverlay = new DaevanionOverlayForm(_services.GetRequiredService<DaevanionService>(), _settings,
            _services.GetRequiredService<DaevanionPlanService>(), _services.GetRequiredService<DaevanionBoardEditService>(),
            _services.GetRequiredService<DaevanionDistributionService>());
        RestoreWindowBounds();

        var webView = new BlazorWebView
        {
            Dock = DockStyle.Fill,
            HostPage = "wwwroot/index.html",
            Services = _services,
        };
        webView.RootComponents.Add<MainRoot>("#app");
        // Diagnosis only (as in Grindcrest): SOULCREST_WEBVIEW_DEBUG_PORT opens DevTools on 127.0.0.1, so the
        // live page can be inspected. Off unless the variable is set.
        var debugPort = int.TryParse(Environment.GetEnvironmentVariable("SOULCREST_WEBVIEW_DEBUG_PORT"), out var port) && port is > 1024 and < 65536 ? port : (int?)null;
        webView.BlazorWebViewInitializing += (_, e) =>
        {
            Directory.CreateDirectory(AppPaths.WebViewDirectory);
            e.UserDataFolder = AppPaths.WebViewDirectory;
            if (debugPort is not null)
                e.EnvironmentOptions = new Microsoft.Web.WebView2.Core.CoreWebView2EnvironmentOptions(
                    $"--remote-debugging-port={debugPort} --remote-debugging-address=127.0.0.1");
        };
        webView.BlazorWebViewInitialized += (_, e) =>
        {
            if (_closing || _cleanupStarted) return;
            if (_overlaysStarted) StartOverlayKeyboard();
            _themeBrowser = e.WebView;
            _themeBrowser.Visible = false;
            _themeBrowser.DefaultBackgroundColor = AppThemeDefinition.ForId(_settings.Current.AppTheme).Background;
            _themeBrowser.CoreWebView2.NavigationStarting += (_, _) =>
            {
                _themePageReady = false;
                _appThemes.InvalidateWeb();
            };
            _themeBrowser.CoreWebView2.NavigationCompleted += (_, navigation) =>
            {
                if (_closing || _cleanupStarted) return;
                _themePageReady = navigation.IsSuccess;
                if (_themePageReady) UpdateAppTheme();
                else
                {
                    _appThemes.ObserveWeb(_appThemes.Snapshot.Revision, null, "NavigationFailed");
                    _themeBrowser.Visible = true;
                }
            };
            // No browser suggestion lists over Soulcrest's own: WebView2 drew its autofill popup over
            // the map search as a box of dots (user report 2026-10-06).
            e.WebView.CoreWebView2.Settings.IsGeneralAutofillEnabled = false;
            e.WebView.CoreWebView2.Settings.IsPasswordAutosaveEnabled = false;
            var mapData = progress.MapDataDirectory;
            if (mapData is not null)
                e.WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(MapDataHost, mapData, CoreWebView2HostResourceAccessKind.Allow);
        };
        Controls.Add(webView);

        _overlay = new PetOverlayForm(
            _services.GetRequiredService<ProgressService>(),
            _services.GetRequiredService<TrackerService>(),
            _settings,
            _services.GetRequiredService<MapTargetsService>());
        // Resolve the session subscriber before TrackerService starts the one shared passive source.
        _dropAlerts = _services.GetRequiredService<RareDropAlertService>();
        _settings.Changed += _dropAlerts.ApplySettings;
        _abyssRankSounds = _services.GetRequiredService<AbyssRankSoundPlayer>();
        _settings.Changed += _abyssRankSounds.ApplySettings;
        _overlayAudio = new OverlayLegacyAudioCoordinator(_dropAlerts,
            _services.GetRequiredService<IAbyssRankOverlaySource>(), _abyssRankSounds,
            () => _settings.Current.AbyssRankReducedMotion);
        _settings.Changed += _overlayAudio.ApplySettings;
        _ = _services.GetRequiredService<NavigationArrivalService>();
        _ = _services.GetRequiredService<FarmedTargetCleaner>(); // removes marks of pets farmed out of view
        _alertsOverlay = new AlertsOverlayForm(_alerts, _settings, progress.MapDataDirectory);
        _eventTimelineOverlay = new EventTimelineOverlayForm(_alerts, _services.GetRequiredService<BossRushService>(), _settings, _services.GetRequiredService<ProgressService>());
        _alertNotifications = new AlertNotificationsForm(_alerts, _settings);
        _bossOverlay = new BossOverlayForm(_services.GetRequiredService<BossRushService>(), _settings, progress, externalAlerts: true);
        _levelingOverlay = new LevelingOverlayForm(_services.GetRequiredService<MapTargetsService>(),
            _services.GetRequiredService<ExplorationService>(), _settings);
        _ = _services.GetRequiredService<CharacterDetectionService>(); // profile follows the character after loading screens
        _ = _services.GetRequiredService<CharacterCombatStateService>(); // persists own-bound title observations even when the calculator is closed
        _ = _services.GetRequiredService<CraftingProficiencyStateService>(); // passive own-entry proficiency history, independent of the selected tab
        _achievementState = _services.GetRequiredService<AchievementStateService>(); // ordered milestones before the shared receiver starts
        _achievementSource = _services.GetRequiredService<Network.NetworkLootService>();
        _achievementOverlay = new AchievementOverlayForm(_services.GetRequiredService<AchievementTrackerService>(), _settings);
        _genusInsightOverlay = new GenusInsightOverlayForm(_services.GetRequiredService<GenusInsightStateService>(), _settings);
        _lootSessions = _services.GetRequiredService<UnifiedLootTrackerService>(); // subscribes before the shared network source starts
        _ = _services.GetRequiredService<ExchangeLootValuationService>(); // new committed facts only; construction performs no HTTP
        _ = _services.GetRequiredService<ExchangeMarketAutoSelectionService>(); // user request 2026-11-10: follow the existing own-character binding
        _ = _services.GetRequiredService<DiagnosticsService>(); // runs along, writes logs\diagnose.txt
        _routeOverlay = new RouteOverlayForm(
            _services.GetRequiredService<MapTrackingService>(),
            _services.GetRequiredService<MapTargetsService>(),
            _settings,
            _services.GetRequiredService<ProgressService>(),
            _services.GetRequiredService<BossRushService>());
        _overlayInteractionTimer.Tick += (_, _) => UpdateOverlayInteractionState();
        OverlayInteraction.Changed += ScheduleOverlayInteraction;
        _placement = _services.GetRequiredService<OverlayPlacementService>();
        _placement.RefreshMonitors(Bounds);
        _placement.Changed += PlacementStateChanged;
        _map.Changed += ScheduleOverlayContext;
        _settings.Changed += ScheduleOverlayContext;
        ApplyOverlayContext();
    }

    private void UpdateAppTheme()
    {
        if (_closing || _cleanupStarted || IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(UpdateAppTheme); }
            catch (InvalidOperationException) when (_closing || _cleanupStarted || IsDisposed || !IsHandleCreated) { }
            return;
        }
        var theme = AppThemeDefinition.ForId(_settings.Current.AppTheme);
        var request = _appThemes.Request(theme.Id);
        try
        {
            BackColor = theme.Background;
            if (_themeBrowser is not null && _themeBrowser.DefaultBackgroundColor != theme.Background)
                _themeBrowser.DefaultBackgroundColor = theme.Background;
            if (IsHandleCreated && (_appThemeHandle != Handle || request.NativeAppliedId != theme.Id || request.NativeError is not null))
            {
                _appThemeHandle = Handle;
                _appThemes.ObserveNative(request.Revision, DarkTitleBar.Apply(Handle, theme) ? null : "TitleBarApplicationFailed");
            }
        }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            _appThemes.ObserveNative(request.Revision, error.GetType().Name);
        }
        if (_themePageReady && _appThemes.Snapshot.WebAppliedId != theme.Id)
            _ = ApplyWebThemeAsync();
    }

    private async Task ApplyWebThemeAsync()
    {
        if (_themeApplying) return;
        _themeApplying = true;
        try
        {
            while (!_closing && !_cleanupStarted && _themePageReady && _themeBrowser?.CoreWebView2 is { } browser)
            {
                var request = _appThemes.Snapshot;
                var theme = AppThemeDefinition.ForId(request.RequestedId);
                try
                {
                    var script = "window.soulcrestAppTheme?.apply(" + System.Text.Json.JsonSerializer.Serialize(theme.Id)
                        + "," + System.Text.Json.JsonSerializer.Serialize(theme.CssVariables) + ") ?? null";
                    var result = await browser.ExecuteScriptAsync(script);
                    var applied = System.Text.Json.JsonSerializer.Deserialize<string>(result);
                    _appThemes.ObserveWeb(request.Revision, applied);
                }
                catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException
                    or System.Text.Json.JsonException)
                {
                    _appThemes.ObserveWeb(request.Revision, null, error.GetType().Name);
                }
                if (_closing || _cleanupStarted) break;
                if (SmokeTest.Enabled)
                {
                    var observed = _appThemes.Snapshot;
                    SmokeTest.Theme = observed.RequestedId;
                    SmokeTest.ThemeApplied = observed.NativeAppliedId == observed.RequestedId
                        && observed.WebAppliedId == observed.RequestedId && observed.NativeError is null && observed.WebError is null;
                    if (observed.NativeError is not null || observed.WebError is not null)
                        SmokeTest.Error = "Main-window theme: " + (observed.NativeError ?? observed.WebError);
                }
                _themeBrowser.Visible = true;
                if (_appThemes.Snapshot.Revision == request.Revision) break;
            }
        }
        finally { _themeApplying = false; }
    }

    private void UpdateLanguage()
    {
        if (_closing || _cleanupStarted || IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(UpdateLanguage); return; }
        Text = (AppPaths.IsTestBuild ? "[TEST] " : "") + UiText.F("Soulcrest – Aion 2 Pet-Begleiter (Tester {0})", AppPaths.Version);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateAppTheme();
        if (_overlaysStarted && !_closing && !_cleanupStarted)
        {
            StartOverlayKeyboard();
            ApplyOverlayContext();
        }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        StopOverlayKeyboard();
        Interlocked.Exchange(ref _contextUpdatePending, 0);
        base.OnHandleDestroyed(e);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (SmokeTest.Enabled || _closing || _cleanupStarted)
            return; // no overlay, no global hotkeys during the self-test
        _hotkeys.Attach(this);
        _overlaysStarted = true;
        StartOverlayKeyboard();
        UpdateOverlayState();
        if (_settings.Current.OverlayEnabled)
            _overlay.Show();
        _ = _bossOverlay.Handle;
        _ = _alertsOverlay.Handle;
        _ = _eventTimelineOverlay.Handle;
        _ = _alertNotifications.Handle;
        _ = _levelingOverlay.Handle;
        _ = _achievementOverlay.Handle;
        _genusInsightOverlay.Start();
        _ = _routeOverlay.Handle; // shown by itself while the map is tracked and targets are marked
        _merchantOverlay.Start();
        _arcanaOverlay.Start();
        _soulBindingOverlay.Start();
        // Saves own Stigma levels with every tab open.
        _stigmaLevels = new(_services.GetRequiredService<OwnSkillStateService>(), _services.GetRequiredService<ArcanaDraft>(), PostStigmaLevels);
        _daevanionOverlay.Start();
        SetOverlayInteractionEnabled(OverlayInteraction.IsAltHeld);
        _overlayInteractionTimer.Start();
        // Like Grindcrest before tracking: ask Windows for capture without the yellow border (a prompt
        // only the first time), outside the capture lock; a bordered session is then restarted.
        _ = _gameCapture.PrepareBorderlessAsync();
        // Look for a new version on GitHub (user request 2026-10-07); the installer replaces the running files.
        var updates = _services.GetRequiredService<UpdateService>();
        updates.ExitRequested += () => BeginInvoke(() => { if (!IsDisposed) Close(); });
        updates.StartAutomaticCheck();
        var ui = _services.GetRequiredService<UiState>();
        _watchdog = UiResponsiveness.Watch(this, () => $"Tab {ui.Tab}, Tracking {(_map.Running ? (_map.Found ? "gefunden" : "sucht") : "aus")}");
        _editorLive = new OverlayEditorLiveHostCoordinator(this,
            _services.GetRequiredService<Soulcrest.App.OverlayEditorKit.IOverlayService>(),
            _services.GetRequiredService<Soulcrest.App.OverlayEditorKit.IOverlayEditorPresentationSource>(),
            _services.GetRequiredService<Soulcrest.App.OverlayEditorKit.IOverlayEditorLiveRenderer>(),
            (window, snapshot) => Soulcrest.App.OverlayEditorKit.OverlayEditorLivePolicy.IsVisible(window.Settings, snapshot, _editorContext),
            preferredMonitor: () =>
            {
                var screen = Screen.FromRectangle(_editorGameBounds ?? Bounds);
                return new OverlayMonitor(screen.DeviceName, screen.DeviceName, screen.Bounds, screen.WorkingArea);
            },
            // User request 2026-11-09: editor windows own their recording preference; retain the safe capture gate.
            visibleInRecordings: () => _gameCapture.CapturesGameWindowOnly);
        UpdateEditorLiveContext();
        _editorLive.Start();
        _editorLive.SetPlacementActive(_placement.Active);
        _tracker.StartIfEnabled();
        if (_settings.Current.MapTrackingActive && _settings.Current.MapRegion is not null)
            _map.Start();
    }

    protected override void WndProc(ref Message m)
    {
        if (!_closing && !_cleanupStarted && OverlayInteraction.ProcessMessage(m.Msg, m.LParam))
            UpdateOverlayInteractionState();
        if (m.Msg == NativeMethods.WM_HOTKEY && !_closing && !_cleanupStarted)
        {
            _hotkeys.ProcessHotkey((int)m.WParam);
        }
        base.WndProc(ref m);
    }

    internal void SetOverlayInteractionEnabled(bool enabled)
    {
        if (_cleanupStarted) return;
        _overlay.SetInteractionEnabled(enabled);
        _achievementOverlay.SetInteractionEnabled(enabled);
        _genusInsightOverlay.SetInteractionEnabled(enabled);
        _bossOverlay.SetInteractionEnabled(enabled);
        _alertsOverlay.SetInteractionEnabled(enabled);
        _eventTimelineOverlay.SetInteractionEnabled(enabled);
        _alertNotifications.SetInteractionEnabled(enabled);
        _levelingOverlay.SetInteractionEnabled(enabled);
    }

    internal void UpdateOverlayState()
    {
        ApplyOverlayContext();
        UpdateOverlayInteractionState();
    }

    private void ApplyOverlayContext()
    {
        if (_closing || _cleanupStarted || _placement.Active) return;
        var networkEnabled = _settings.Current.LootTrackingEnabled && _worldContext.HasLocationFacts;
        var source = _worldContext.Snapshot;
        var networkInInstance = networkEnabled ? EffectiveFeaturePolicy.ConfirmedInstance(source) : null;
        var mode = EffectiveFeaturePolicy.TrackingMode(networkEnabled, source);
        var context = new OverlayContext(_map.Running, _map.Found, _map.WorldMapOpen, _map.EscMenuOpen,
            networkInInstance ?? (!networkEnabled && _map.InInstance), networkInInstance)
            { VisualObservationSuspended = mode == MapTrackingMode.NetworkSuspended };
        bool Suppressed(string id) => OverlayVisibilityPolicy.IsSuppressed(_settings.Current, id, context);
        _lootContextSuppressed = Suppressed("loot");
        _overlay.SetSuppressed(_lootContextSuppressed);
        _achievementOverlay.SetSuppressed(Suppressed("achievements"));
        _genusInsightOverlay.SetSuppressed(Suppressed("genus-insight"));
        _levelingOverlay.SetSuppressed(Suppressed("leveling"));
        _bossOverlay.SetSuppressed(Suppressed("boss"));
        _alertsOverlay.SetSuppressed(Suppressed("alerts"));
        _alertNotifications.SetSuppressed(Suppressed("notifications"));
        _eventTimelineOverlay.SetSuppressed(Suppressed("event-timeline"));
        _routeOverlay.SetSuppressed(context.VisualObservationSuspended || _map.Running && _map.EscMenuOpen);
        UpdateEditorLiveContext();
    }

    internal void UpdateOverlayInteractionState()
    {
        if (_closing || _cleanupStarted) return;
        if (_placement.Active) { SetOverlayInteractionEnabled(false); return; }
        if (_overlaysStarted)
        {
            var now = Environment.TickCount64;
            if (_foregroundCheckedAt == 0 || now - _foregroundCheckedAt >= 100)
            {
                var foreground = Soulcrest.App.Capture.MonitorCapture.ForegroundGameWindowBounds();
                _gameInForeground = foreground is not null;
                _editorGameBounds = foreground ?? Soulcrest.App.Capture.MonitorCapture.GameWindowBounds();
                _gameWindowAvailable = _editorGameBounds is not null;
                _foregroundCheckedAt = now;
            }
            UpdateForegroundVisibility(_gameInForeground);
            UpdateEditorLiveContext();
        }
        var alt = OverlayInteraction.IsAltHeld;
        var shift = OverlayInteraction.IsShiftHeld;
        SetOverlayInteractionEnabled(alt);
        ObserveDiagnosticOverlays();
        if (_lastAlt != alt || _lastShift != shift)
        {
            _lastAlt = alt;
            _lastShift = shift;
            LogFile.Append("overlay-input.log", $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} overlay modifiers: alt={alt}, shift={shift}, suppressed={_lootContextSuppressed}; {OverlayInteraction.State}{Environment.NewLine}");
        }
    }

    private void UpdateOverlayAudioContext(bool placementHidden = false) => _overlayAudio.SetContextAllowed(
        _overlaysStarted && !_closing && !_cleanupStarted && !SmokeTest.Enabled
        && !placementHidden && !_placementPresented && !_placement.Active
        && !OverlayVisibilityPolicy.IsForegroundSuppressed(_settings.Current, _gameInForeground));

    private void ObserveDiagnosticOverlays()
    {
        if (!Soulcrest.App.OverlayEditorKit.OverlayEditorLiveDiagnostics.Enabled) return;
        // Run only on the existing host UI loop. Never access native window state from a contributor.
        void Observe(string id, Form form) => _diagnosticOverlayRuntime.Observe(id,
            !form.IsDisposed && form.Visible, form.IsHandleCreated, form.IsDisposed);
        Observe("loot", _overlay);
        Observe("achievements", _achievementOverlay);
        Observe("genus-insight", _genusInsightOverlay);
        Observe("boss", _bossOverlay);
        Observe("leveling", _levelingOverlay);
        Observe("alerts", _alertsOverlay);
        Observe("notifications", _alertNotifications);
        Observe("event-timeline", _eventTimelineOverlay);
        Observe("map", _routeOverlay);
        Observe("merchant", _merchantOverlay);
        Observe("daevanion", _daevanionOverlay);
    }

    private void UpdateEditorLiveContext()
    {
        var next = new Soulcrest.App.OverlayEditorKit.OverlayEditorLiveContext(_gameWindowAvailable, _gameInForeground,
            _settings.Current.OverlayShowMode == "always",
            Soulcrest.App.OverlayEditorKit.OverlayEditorLivePolicy.Area(_settings.Current.LootTrackingEnabled && _worldContext.HasLocationFacts, _worldContext.Snapshot),
            _map.OverlayVisualContext);
        if (next == _editorContext) return;
        _editorContext = next;
        _editorLive?.Invalidate();
    }

    internal void UpdateForegroundVisibility(bool gameInForeground)
    {
        var suppressed = OverlayVisibilityPolicy.IsForegroundSuppressed(_settings.Current, gameInForeground);
        _overlay.SetForegroundSuppressed(suppressed);
        _achievementOverlay.SetForegroundSuppressed(suppressed);
        _genusInsightOverlay.SetForegroundSuppressed(suppressed);
        _bossOverlay.SetForegroundSuppressed(suppressed);
        _levelingOverlay.SetForegroundSuppressed(suppressed);
        _alertsOverlay.SetForegroundSuppressed(suppressed);
        _alertNotifications.SetForegroundSuppressed(suppressed);
        _eventTimelineOverlay.SetForegroundSuppressed(suppressed);
        _routeOverlay.SetForegroundSuppressed(suppressed);
        _merchantOverlay.SetForegroundSuppressed(suppressed);
        _arcanaOverlay.SetForegroundSuppressed(suppressed);
        _soulBindingOverlay.SetForegroundSuppressed(suppressed);
        _daevanionOverlay.SetForegroundSuppressed(suppressed);
        UpdateOverlayAudioContext();
    }

    private void ScheduleOverlayContext()
    {
        if (_closing || _cleanupStarted || IsDisposed || !IsHandleCreated) return;
        // Queue UI-thread events too: visibility callbacks may publish a newer world/settings state
        // while the current context is still being applied to the remaining HUDs.
        if (Interlocked.Exchange(ref _contextUpdatePending, 1) != 0) return;
        try
        {
            BeginInvoke(() =>
            {
                Interlocked.Exchange(ref _contextUpdatePending, 0);
                ApplyOverlayContext();
            });
        }
        catch (InvalidOperationException) when (_closing || _cleanupStarted || IsDisposed || !IsHandleCreated)
        {
            Interlocked.Exchange(ref _contextUpdatePending, 0);
        }
    }

    private void PostStigmaLevels(Action work)
    {
        if (_closing || _cleanupStarted || IsDisposed) return;
        try { BeginInvoke(work); }
        catch (InvalidOperationException) when (_closing || _cleanupStarted || IsDisposed || !IsHandleCreated) { }
    }

    private void ScheduleOverlayInteraction()
    {
        if (_closing || _cleanupStarted || IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(UpdateOverlayInteractionState); }
        catch (InvalidOperationException) when (_closing || _cleanupStarted || IsDisposed || !IsHandleCreated) { }
    }

    private void PlacementStateChanged()
    {
        if (_closing || _cleanupStarted || !IsHandleCreated || !_overlaysStarted || SmokeTest.Enabled) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(PlacementStateChanged); }
            catch (InvalidOperationException) when (_closing || _cleanupStarted || IsDisposed || !IsHandleCreated) { }
            return;
        }
        if (_placementTransition) return;
        _placementTransition = true;
        try
        {
            if (_placement.Active)
            {
                if (_placementWindow is { IsDisposed: false }) return;
                _placementPresented = true;
                SetOverlayPlacementHidden(true);
                var window = new OverlayPlacementForm(_settings, _placement, _services.GetRequiredService<OverlayPreviewRenderer>(),
                    _services.GetRequiredService<Soulcrest.App.OverlayEditorKit.IOverlayEditorPresentationSource>(),
                    _services.GetRequiredService<Soulcrest.App.OverlayEditorKit.IOverlayEditorBitmapRenderer>());
                _placementWindow = window;
                window.FormClosed += PlacementWindowClosed;
                window.Show(this);
            }
            else if (_placementWindow is { IsDisposed: false, PlacementClosing: false } window)
            {
                // An asynchronous editor save may defer closing. Keep the live panels hidden
                // and retain this window until its own FormClosed notification.
                window.RequestEnd();
                if (window.IsDisposed && ReferenceEquals(_placementWindow, window)) _placementWindow = null;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException
            or System.Runtime.InteropServices.ExternalException or IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            LogFile.Append("overlay-placement.log", $"{DateTime.Now:O} placement startup: {error.GetType().Name}{Environment.NewLine}");
            var window = _placementWindow;
            _placementWindow = null;
            if (window is not null) { window.FormClosed -= PlacementWindowClosed; window.Dispose(); }
            _placement.Fail("Place Mode konnte nicht geöffnet werden.");
        }
        finally
        {
            _placementTransition = false;
            if (!_placement.Active && _placementWindow is null) RestoreAfterPlacement();
            else if (!_placement.Active && _placementWindow is { IsDisposed: false, PlacementClosing: false }) PlacementStateChanged();
        }
    }

    private void PlacementWindowClosed(object? sender, FormClosedEventArgs e)
    {
        if (sender is not OverlayPlacementForm window) return;
        window.FormClosed -= PlacementWindowClosed;
        if (ReferenceEquals(_placementWindow, window)) _placementWindow = null;
        window.Dispose();
        if (_closing || _cleanupStarted) return;
        _placement.Stop();
        RestoreAfterPlacement();
    }

    private void RestoreAfterPlacement()
    {
        if (!_placementPresented || _closing || _cleanupStarted) return;
        _placementPresented = false;
        UpdateOverlayState();
        SetOverlayPlacementHidden(false);
    }

    private void SetOverlayPlacementHidden(bool hidden)
    {
        _editorLive?.SetPlacementActive(hidden);
        UpdateOverlayAudioContext(hidden);
        _overlay.SetPlacementHidden(hidden);
        _achievementOverlay.SetPlacementHidden(hidden);
        _genusInsightOverlay.SetPlacementHidden(hidden);
        _bossOverlay.SetPlacementHidden(hidden);
        _levelingOverlay.SetPlacementHidden(hidden);
        _alertsOverlay.SetPlacementHidden(hidden);
        _alertNotifications.SetPlacementHidden(hidden);
        _eventTimelineOverlay.SetPlacementHidden(hidden);
        _routeOverlay.SetPlacementHidden(hidden);
        _merchantOverlay.SetPlacementHidden(hidden);
        _arcanaOverlay.SetPlacementHidden(hidden);
        _soulBindingOverlay.SetPlacementHidden(hidden);
        _daevanionOverlay.SetPlacementHidden(hidden);
    }

    private void StartOverlayKeyboard() => _overlayKeyboardStarted = OverlayInteraction.StartKeyboard(Handle);

    private void ExecuteOverlayHotkey(string action)
    {
        if (_closing || _cleanupStarted || _placement.Active) return;
        switch (action)
        {
            case "loot.toggle": ToggleOverlay(); return;
            case "loot.unlock": if (_overlay.Visible) _overlay.ToggleManualInteractionFromHotkey(); return;
            case "achievements.unlock": if (_achievementOverlay.Visible) _achievementOverlay.ToggleManualInteractionFromHotkey(); return;
            case "genus-insight.unlock": if (_genusInsightOverlay.Visible) _genusInsightOverlay.ToggleManualInteractionFromHotkey(); return;
            case "alerts.unlock": if (_alertsOverlay.Visible) _alertsOverlay.ToggleManualInteractionFromHotkey(); return;
            case "notifications.unlock": if (_alertNotifications.Visible) _alertNotifications.ToggleManualInteractionFromHotkey(); return;
            case "event-timeline.unlock": if (_eventTimelineOverlay.Visible) _eventTimelineOverlay.ToggleManualInteractionFromHotkey(); return;
            case "boss.unlock": if (_bossOverlay.Visible) _bossOverlay.ToggleManualInteractionFromHotkey(); return;
            case "leveling.unlock": if (_levelingOverlay.Visible) _levelingOverlay.ToggleManualInteractionFromHotkey(); return;
        }
        _settings.Update(s => OverlayHotkeys.ToggleVisibility(s, action));
        UpdateOverlayState();
    }

    public void ToggleOverlay()
    {
        var enabled = !_settings.Current.OverlayEnabled;
        _settings.Update(s => s.OverlayEnabled = enabled);
        if (enabled) _overlay.Show();
        else _overlay.Hide();
        UpdateOverlayState();
    }

    /// <summary>Restores the saved window position and size (when it is still on a screen).</summary>
    private void RestoreWindowBounds()
    {
        if (_settings.Current.MainWindowBounds is not { } saved)
            return;
        var visible = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(saved.X + 40, saved.Y + 10, Math.Max(1, saved.Width - 80), 40)));
        if (!visible)
            return;
        StartPosition = FormStartPosition.Manual;
        Bounds = saved;
        if (_settings.Current.MainWindowMaximized)
            WindowState = FormWindowState.Maximized;
    }

    private void SaveWindowBounds()
    {
        // The self-test runs hidden in the default size: never save that as the user's window.
        if (WindowState == FormWindowState.Minimized || SmokeTest.Enabled)
            return;
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        var maximized = WindowState == FormWindowState.Maximized;
        if (_settings.Current.MainWindowBounds == bounds && _settings.Current.MainWindowMaximized == maximized)
            return;
        _settings.Update(s =>
        {
            s.MainWindowBounds = bounds;
            s.MainWindowMaximized = maximized;
        });
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        // The self-test never shows its window but still has to render every page.
        if (!SmokeTest.Enabled) _mainWindow.Update(WindowState != FormWindowState.Minimized);
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        SaveWindowBounds();
        _placement.RefreshMonitors(Bounds);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // WebView disposal can pump window messages. A second WM_CLOSE must not resolve
        // services from a provider whose shutdown already started.
        if (_closing || _cleanupStarted)
        {
            return;
        }
        base.OnFormClosing(e);
        if (e.Cancel || _cleanupStarted) return;
        if (_placementWindow is { IsDisposed: false } placementWindow)
        {
            placementWindow.RequestEnd();
            if (!placementWindow.PendingPlacementSave.IsCompleted)
            {
                e.Cancel = true;
                if (!_waitingPlacementShutdown)
                {
                    _waitingPlacementShutdown = true;
                    _ = FinishPlacementShutdownAsync(placementWindow.PendingPlacementSave);
                }
                return;
            }
        }
        _closing = true;
        _alertSoundDelivery.Dispose();
        _overlayAudio.Dispose();
        _editorLive?.Dispose();
        _placement.Stop();
        _overlaysStarted = false;
        _overlayInteractionTimer.Stop();
        StopOverlayKeyboard();
        SetOverlayInteractionEnabled(false);
        StopWatchdog();
        SaveWindowBounds();
        _hotkeys.Detach();
        StopTracking();
        _overlay.Close();
        _achievementOverlay.Close();
        _genusInsightOverlay.Close();
        _bossOverlay.Close();
        _alertsOverlay.Close();
        _eventTimelineOverlay.Close();
        _alertNotifications.Close();
        _levelingOverlay.Close();
        _routeOverlay.Close();
        _merchantOverlay.Close();
        _arcanaOverlay.Close();
        _soulBindingOverlay.Close();
        _daevanionOverlay.Close();
    }

    private async Task FinishPlacementShutdownAsync(Task pendingSave)
    {
        try { await pendingSave; }
        catch (Exception error) { LogFile.Append("overlay-placement.log", $"{DateTime.Now:O} placement shutdown: {error.GetType().Name}{Environment.NewLine}"); }
        finally
        {
            _waitingPlacementShutdown = false;
            if (!_closing && !_cleanupStarted && !IsDisposed) Close();
        }
    }

    private void StopWatchdog() => Interlocked.Exchange(ref _watchdog, null)?.Dispose();

    private void StopTracking()
    {
        if (_trackingStopped) return;
        _trackingStopped = true;
        _lootSessions.StopReadingHistory(); // long histories must not delay closing (and the update installer)
        _tracker?.Dispose();
        _achievementSource.WaitForAchievementNotificationsAsync().GetAwaiter().GetResult();
        _achievementState.FlushAsync().GetAwaiter().GetResult();
        // Drain already accepted loot before progress unsubscribes during DI disposal. No capture
        // or new receipt is started here; a recovered journal never reannounces its old rewards.
        try { _lootSessions.FlushAsync().GetAwaiter().GetResult(); }
        catch (ObjectDisposedException) { /* An already disposed recorder has drained its worker. */ }
        _map?.Shutdown();
    }

    private void StopOverlayKeyboard()
    {
        if (!_overlayKeyboardStarted) return;
        _overlayKeyboardStarted = false;
        OverlayInteraction.StopKeyboard();
    }

    protected override void Dispose(bool disposing)
    {
        if (!disposing) { base.Dispose(false); return; }
        if (_cleanupStarted) return;
        _cleanupStarted = true;
        _alertSoundDelivery.Dispose();
        StopWatchdog();
        _overlaysStarted = false;
        OverlayInteraction.Changed -= ScheduleOverlayInteraction;
        _placement.Changed -= PlacementStateChanged;
        _overlayAudio.Dispose();
        _editorLive?.Dispose();
        _placementWindow?.Dispose();
        _placement.Stop();
        _overlayInteractionTimer.Dispose();
        StopOverlayKeyboard();
        _settings.Changed -= UpdateLanguage;
        _settings.Changed -= UpdateAppTheme;
        _settings.Changed -= ScheduleOverlayContext;
        _settings.Changed -= _dropAlerts.ApplySettings;
        _settings.Changed -= _abyssRankSounds.ApplySettings;
        _settings.Changed -= _overlayAudio.ApplySettings;
        _map.Changed -= ScheduleOverlayContext;
        _worldContext.Changed -= ScheduleOverlayContext;
        _stigmaLevels?.Dispose();
        _hotkeys.Invoked -= ExecuteOverlayHotkey;
        _hotkeys.Detach();
        _closing = true;
        try
        {
            StopTracking();
            _overlay?.Dispose();
            _achievementOverlay?.Dispose();
            _genusInsightOverlay?.Dispose();
            _bossOverlay?.Dispose();
            _alertsOverlay?.Dispose();
            _eventTimelineOverlay?.Dispose();
            _alertNotifications?.Dispose();
            _levelingOverlay?.Dispose();
            _routeOverlay?.Dispose();
            _merchantOverlay?.Dispose();
            _arcanaOverlay?.Dispose();
            _soulBindingOverlay?.Dispose();
            _daevanionOverlay?.Dispose();
        }
        finally
        {
            // Blazor components still need their services while they unsubscribe and dispose.
            try { base.Dispose(true); }
            finally { _services?.Dispose(); }
        }
    }
}
