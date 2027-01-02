using System.Text.Json;
using Soulcrest.App.Capture;
using Soulcrest.App.Combat;
using Soulcrest.App.Network;
using Soulcrest.App.Overlay;
using Soulcrest.App.OverlayEditorKit;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class DiagnosticContributorCoverageTests
{
    [Fact]
    public async Task EditorDiagnosisDistinguishesBlockedVisibleFailedAndDisabledWithoutStartingRendering()
    {
        var path = Path.Combine(AppPaths.DataDirectory, "editor-diagnosis-" + Guid.NewGuid().ToString("N"));
        using var editor = new OverlayService(path);
        OverlayEditorRenderDiagnostics.Current.Success();
        try
        {
            foreach (var window in editor.Overlays.ToArray())
                Assert.True((await editor.SaveAsync(window.Id, window.Settings with { Enabled = true })).Succeeded);
            var contributor = DiagnosticContributors.Create(new ExistingOnlyProvider(editor))
                .Single(item => item.FeatureIds.Contains("overlay-editor"));
            var blocked = contributor.Collect("overlay-editor");
            Assert.Equal(DiagnosticStatus.Waiting, blocked.Status);
            Assert.Equal(0, blocked.Facts["visibleOverlays"]);
            editor.SetRuntimeState(editor.SelectedOverlayId, true);
            Assert.Equal(DiagnosticStatus.Healthy, contributor.Collect("overlay-editor").Status);
            editor.SetRuntimeState(editor.SelectedOverlayId, false);
            OverlayEditorRenderDiagnostics.Current.Failure(OverlayEditorRenderStage.Host, new IOException("private-path"));
            var failed = contributor.Collect("overlay-editor");
            Assert.Equal(DiagnosticStatus.Error, failed.Status);
            Assert.Equal("Host", failed.Facts["lastRenderFailureStage"]);
            Assert.Equal(nameof(IOException), failed.Facts["lastRenderExceptionType"]);
            Assert.DoesNotContain("private-path", JsonSerializer.Serialize(failed));
            foreach (var window in editor.Overlays.ToArray())
                Assert.True((await editor.SaveAsync(window.Id, window.Settings with { Enabled = false })).Succeeded);
            Assert.Equal(DiagnosticStatus.Disabled, contributor.Collect("overlay-editor").Status);
        }
        finally { OverlayEditorRenderDiagnostics.Current.Success(); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EditorDiagnosisCountsSavedLockChoicesWithoutChangingSettingsOrStartingOverlays(bool firstLocked)
    {
        var path = Path.Combine(AppPaths.DataDirectory, "editor-lock-diagnosis-" + Guid.NewGuid().ToString("N"));
        using var editor = new OverlayService(path);
        Assert.True(editor.Overlays.Count > 1);
        foreach (var (window, index) in editor.Overlays.Select((window, index) => (window, index)).ToArray())
        {
            Assert.True((await editor.SaveAsync(window.Id, window.Settings with { Enabled = index != 0 })).Succeeded);
            Assert.True((await editor.SaveLockAsync(window.Id, index == 0 ? firstLocked : !firstLocked)).Succeeded);
        }
        var before = editor.Overlays.ToArray();
        var files = Directory.GetFiles(path, "*", SearchOption.AllDirectories).ToDictionary(file => file, File.ReadAllBytes);
        var changes = 0;
        editor.Changed += () => changes++;
        var contributor = DiagnosticContributors.Create(new ExistingOnlyProvider(editor))
            .Single(item => item.FeatureIds.Contains("overlay-editor"));

        var result = contributor.Collect("overlay-editor");

        Assert.Equal(firstLocked ? 1 : before.Length - 1, result.Facts["lockedWindows"]);
        Assert.Equal(firstLocked ? before.Length - 1 : 1, result.Facts["unlockedWindows"]);
        Assert.Equal(before, editor.Overlays);
        Assert.Equal(0, changes);
        Assert.All(editor.Overlays, window =>
        {
            Assert.False(editor.GetState(window.Id).IsVisible);
            Assert.False(editor.GetState(window.Id).Previewing);
        });
        Assert.All(files, pair => Assert.Equal(pair.Value, File.ReadAllBytes(pair.Key)));
        Assert.Equal(files.Count, Directory.GetFiles(path, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void ProductRegistriesHaveExplicitSelectableDiagnosticCoverage()
    {
        var ids = DiagnosticFeatureCatalog.All.Select(feature => feature.Id).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(DiagnosticFeatureCatalog.All.Count, ids.Count);
        Assert.Equal(7, DiagnosticFeatureCatalog.All.Select(feature => feature.Group).Distinct().Count());
        Assert.All(CombatWorkspaceCatalog.Sections, section => Assert.Contains("combat-" + section.Id, ids));
        Assert.All(OverlayRegistry.All, overlay => Assert.Contains("overlay-" + overlay.Id, ids));
        Assert.All(OverlayCatalog.Widgets, widget => Assert.Contains("widget-" + widget.Kind, ids));
        Assert.Contains("widget-" + OverlayLockWidget.Kind, ids);
        Assert.Contains("overlay-hotkeys", ids);
        Assert.All(DiagnosticFeatureCatalog.All, feature => Assert.All(feature.Dependencies, dependency => Assert.Contains(dependency, ids)));
    }

    [Fact]
    public void SelectionIncludesTransitiveDependenciesWithoutUnrelatedFeatures()
    {
        var resolved = DiagnosticFeatureCatalog.Resolve(["widget-genus-insight", "widget-genus-insight"]);
        var ids = resolved.Select(feature => feature.Id).ToArray();
        Assert.Contains("combat-genus-insight", ids);
        Assert.Contains("overlay-editor", ids);
        Assert.Contains("network", ids);
        Assert.Contains("system", ids);
        Assert.DoesNotContain("loot-market", ids);
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.Empty(DiagnosticFeatureCatalog.Resolve([]));
        Assert.Throws<ArgumentException>(() => DiagnosticFeatureCatalog.Resolve(["unknown-private-feature"]));
    }

    [Fact]
    public void EveryFeatureHasExactlyOneContributorAndRegistrationResolvesNothing()
    {
        var provider = new ExistingOnlyProvider();
        var contributors = DiagnosticContributors.Create(provider);
        Assert.Equal(0, provider.Reads);
        Assert.Equal(7, contributors.Count);
        Assert.All(DiagnosticFeatureCatalog.All, feature =>
            Assert.Single(contributors, contributor => contributor.FeatureIds.Contains(feature.Id)));
        Assert.Throws<ArgumentException>(() => contributors[0].Collect("unknown"));
    }

    [Theory]
    [InlineData("bound-kina")]
    [InlineData("bound-kina-hour")]
    public async Task BoundKinaWidgetsHaveSelectableAbyssAndPveDiagnosisWithoutStartingSources(string kind)
    {
        var path = Path.Combine(AppPaths.DataDirectory, "bound-kina-diagnosis-" + Guid.NewGuid().ToString("N"));
        using var editor = new OverlayService(path, new OverlayCollectionSettings());
        var selected = "widget-" + kind;
        var features = DiagnosticFeatureCatalog.Resolve([selected]).Select(feature => feature.Id).ToArray();
        Assert.Contains("loot-abyss", features);
        Assert.Contains("loot-pve", features);
        Assert.Contains("overlay-editor", features);
        Assert.DoesNotContain("loot-market", features);
        var contributor = DiagnosticContributors.Create(new ExistingOnlyProvider(editor))
            .Single(item => item.FeatureIds.Contains(selected));
        Assert.True((await editor.SaveAsync(editor.Settings with { Enabled = true, Widgets = [OverlayCatalog.CreateWidget(kind)] })).Succeeded);
        var result = contributor.Collect(selected);
        Assert.Equal(DiagnosticStatus.Unavailable, result.Status);
        Assert.Equal(1, result.Facts["instances"]);
        Assert.Equal(0, result.Facts["visibleWindows"]);
        Assert.Equal(false, result.Facts["sourceAvailable"]);
        Assert.Equal(false, result.Facts["qualified"]);
        Assert.Equal(false, result.Facts["boundKnown"]);
        editor.SetRuntimeState(editor.SelectedOverlayId, true);
        Assert.Equal(DiagnosticStatus.Unavailable, contributor.Collect(selected).Status);
        var settings = new SettingsService();
        settings.Current.LootTrackingEnabled = false;
        var disabled = DiagnosticContributors.Create(new ExistingOnlyProvider(editor, settings))
            .Single(item => item.FeatureIds.Contains(selected));
        Assert.Equal(DiagnosticStatus.Disabled, disabled.Collect(selected).Status);
        settings.Current.LootTrackingEnabled = true;
        settings.Current.AbyssTrackingEnabled = false;
        Assert.Equal(DiagnosticStatus.Unavailable, disabled.Collect(selected).Status);
        settings.Current.AbyssTrackingEnabled = true;
        settings.Current.MonsterLootTrackingEnabled = false;
        Assert.Equal(DiagnosticStatus.Unavailable, disabled.Collect(selected).Status);
        settings.Current.AbyssTrackingEnabled = false;
        Assert.Equal(DiagnosticStatus.Disabled, disabled.Collect(selected).Status);
    }

    [Fact]
    public async Task TopGearDiagnosisReadsTheCurrentClassWithoutChangingThePlan()
    {
        var draft = new ArcanaDraft();
        var contributor = DiagnosticContributors.Create(new ExistingOnlyProvider(draft)).Single(item => item.FeatureIds.Contains("combat-top-gear"));
        Assert.Equal(DiagnosticStatus.Waiting, contributor.Collect("combat-top-gear").Status);
        draft.Select("Fighter", null);
        var facts = contributor.Collect("combat-top-gear").Facts;
        Assert.Equal((9, 100, 14, 0, false), (facts["classes"], facts["players"], facts["piecesWithItems"], facts["plannedPieces"], facts["applied"]));
        Assert.Empty(draft.Build.Gear);
        await draft.ApplyTopGear([]);
        var result = contributor.Collect("combat-top-gear");
        Assert.Equal(DiagnosticStatus.Healthy, result.Status);
        Assert.Equal((14, true, false), (result.Facts["plannedPieces"], result.Facts["applied"], result.Facts["problem"]));
        Assert.Contains("combat-gear", DiagnosticFeatureCatalog.Resolve(["combat-top-gear"]).Select(f => f.Id));
    }

    [Fact]
    public async Task TargetGearDiagnosisCountsChosenPiecesOnly()
    {
        var draft = new ArcanaDraft();
        var contributor = DiagnosticContributors.Create(new ExistingOnlyProvider(draft)).Single(item => item.FeatureIds.Contains("combat-target-gear"));
        Assert.Equal(DiagnosticStatus.Waiting, contributor.Collect("combat-target-gear").Status);
        draft.Select("Cleric", null);
        await draft.Bind("ring1", new("Splendent Ebony Dragon Lord Ring", ["-", "-", "-", "-", "-"]));
        Assert.Equal(0, contributor.Collect("combat-target-gear").Facts["targetPieces"]);
        await draft.Bind("guard", new("Ancient Spirit Guard", ["-", "-", "-", "-", "-"], null, 22));
        var result = contributor.Collect("combat-target-gear");
        Assert.Equal(DiagnosticStatus.Healthy, result.Status);
        Assert.Equal((1, 0, 1), (result.Facts["targetPieces"], result.Facts["targetsWithoutValues"], result.Facts["targetsWithStars"]));
        draft.SetAccessoryGoal("synthetic/15", (310420003, 20), 310440018, 310420003);
        Assert.Equal(1, contributor.Collect("combat-target-gear").Facts["targetAccessories"]);
        draft.SetAccessoryGoal("synthetic/15", null, 310420003, 310440018);
        Assert.Equal(0, contributor.Collect("combat-target-gear").Facts["targetAccessories"]);
    }

    [Fact]
    public void AbsentSourcesStayUnavailableAndDoNotBecomeHealthyZeroValues()
    {
        var contributors = DiagnosticContributors.Create(new ExistingOnlyProvider());
        foreach (var feature in DiagnosticFeatureCatalog.All.Where(feature => feature.Id != "system"))
        {
            var result = contributors.Single(contributor => contributor.FeatureIds.Contains(feature.Id)).Collect(feature.Id);
            Assert.Equal(DiagnosticStatus.Unavailable, result.Status);
            Assert.False(Assert.IsType<bool>(result.Facts["serviceAvailable"]));
            Assert.DoesNotContain("packets", result.Facts.Keys);
        }
    }

    [Fact]
    public void DiagnosisDoesNotStartSourcesChangeSettingsOrExportArbitraryServiceStrings()
    {
        const string privateText = "Synthetic private identity C:/private/example 192.0.2.8";
        var settings = new SettingsService();
        settings.Current.UiLanguage = privateText;
        settings.Current.NameLanguage = privateText;
        settings.Current.DetectedGameLanguage = privateText;
        settings.Current.LootTrackingEnabled = false;
        var progress = new ProgressService();
        using var capture = new GameCaptureService();
        using var network = new NetworkLootService(progress);
        using var map = new MapTrackingService(settings, progress, capture);
        map.Status = privateText;
        network.Status = privateText;
        var before = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
        var contributors = DiagnosticContributors.Create(new ExistingOnlyProvider(settings, progress, capture, network, map));
        var results = DiagnosticFeatureCatalog.All.Select(feature => contributors.Single(contributor =>
            contributor.FeatureIds.Contains(feature.Id)).Collect(feature.Id)).ToArray();
        Assert.DoesNotContain(privateText, JsonSerializer.Serialize(results));
        Assert.False(network.Running);
        Assert.False(map.Running);
        Assert.Equal(0, capture.Diagnostics.Grabs);
        Assert.False(settings.Current.LootTrackingEnabled);
        Assert.Equal(before, File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null);
        Assert.Equal(DiagnosticStatus.Disabled, results.Single(result => result.FeatureId == "network").Status);
        Assert.All(results.SelectMany(result => result.Facts.Values), value => Assert.True(value is null or bool or byte or int or long or double or decimal or string or DateTime or DateTimeOffset,
            "Diagnostic facts must be explicitly projected primitive values."));
    }

    [Fact]
    public void EnabledNetworkWithoutReceptionWaitsAndDisabledPreferenceRemainsDistinct()
    {
        var settings = new SettingsService();
        settings.Current.LootTrackingEnabled = true;
        var progress = new ProgressService();
        using var network = new NetworkLootService(progress);
        var contributors = DiagnosticContributors.Create(new ExistingOnlyProvider(settings, network));
        var contributor = contributors.Single(item => item.FeatureIds.Contains("network"));
        Assert.Equal(DiagnosticStatus.Waiting, contributor.Collect("network").Status);
        settings.Current.LootTrackingEnabled = false;
        Assert.Equal(DiagnosticStatus.Disabled, contributor.Collect("network").Status);
        Assert.False(network.Running);
    }

    [Theory]
    [InlineData(true, true, false, 7L, 0L, DiagnosticStatus.Warning)]
    [InlineData(true, true, false, 7L, 1L, DiagnosticStatus.Healthy)]
    [InlineData(true, true, false, 0L, 0L, DiagnosticStatus.Waiting)]
    [InlineData(true, false, false, 7L, 0L, DiagnosticStatus.Waiting)]
    [InlineData(true, true, true, 7L, 0L, DiagnosticStatus.Error)]
    [InlineData(false, true, false, 7L, 0L, DiagnosticStatus.Disabled)]
    public void NetworkDiagnosisDistinguishesReceptionFromDecodedMessages(bool enabled, bool running, bool error,
        long packets, long messages, DiagnosticStatus expected)
    {
        var settings = new SettingsService();
        settings.Current.LootTrackingEnabled = enabled;
        using var network = new NetworkLootService(new ProgressService());
        network.Running = running;
        network.StatusIsError = error;
        network.Packets = packets;
        network.Messages = messages;
        const string privateStatus = "Synthetic private identity C:/private/example 192.0.2.8";
        network.Status = privateStatus;
        var contributor = DiagnosticContributors.Create(new ExistingOnlyProvider(settings, network))
            .Single(item => item.FeatureIds.Contains("network"));

        var result = contributor.Collect("network");

        Assert.Equal(expected, result.Status);
        Assert.Equal(packets, result.Facts["packets"]);
        Assert.Equal(messages, result.Facts["messages"]);
        Assert.Equal(running && packets > 0 && messages == 0, result.Facts["receptionWithoutDecodedMessages"]);
        if (expected == DiagnosticStatus.Warning)
            Assert.Equal("Pakete werden empfangen, aber noch keine Nachrichten dekodiert. Prüfe Verbindungszuordnung und Nachrichtenrahmen.", result.Summary);
        Assert.DoesNotContain(privateStatus, JsonSerializer.Serialize(result));
        Assert.Equal(running, network.Running);
        Assert.Equal(enabled, settings.Current.LootTrackingEnabled);
    }

    [Theory]
    [InlineData("tcp-reset", "tcp-reset")]
    [InlineData("Synthetic private reason 192.0.2.8", "other")]
    public void NetworkDiagnosisNamesOnlyKnownResetReasonsAndNeverTheCharacter(string reason, string exported)
    {
        using var network = new NetworkLootService(new ProgressService());
        network.ObserveIdentity("synthetic-own", new(101, 501, 300, "Synthetic profile"), DateTimeOffset.UnixEpoch.AddDays(20000));
        var contributor = DiagnosticContributors.Create(new ExistingOnlyProvider(network)).Single(item => item.FeatureIds.Contains("network"));
        Assert.Equal(true, contributor.Collect("network").Facts["identityBound"]);

        network.ProcessProgressGap("*", reason);

        var result = contributor.Collect("network");
        Assert.Equal(false, result.Facts["identityBound"]);
        Assert.Equal(exported, result.Facts["lastResetReason"]);
        Assert.DoesNotContain("Synthetic p", JsonSerializer.Serialize(result));
    }

    [Fact]
    public void PetDungeonDiagnosticsExposeOnlyAnonymousCatalogCountsWithoutStartingSources()
    {
        var progress = new ProgressService();
        using var network = new NetworkLootService(progress);
        var contributors = DiagnosticContributors.Create(new ExistingOnlyProvider(progress, network));
        var result = contributors.Single(item => item.FeatureIds.Contains("pets")).Collect("pets");
        var sources = Soulcrest.Core.Pets.PetAcquisitionCatalog.All.Values.ToArray();
        Assert.Equal(sources.Length, result.Facts["dungeonPets"]);
        Assert.Equal(sources.Count(pet => pet.Sources.Any(source => source.HasAvailableVariants)), result.Facts["dungeonAvailablePets"]);
        Assert.Equal(sources.Count(pet => pet.Sources.Any(source => source.HasUpcomingVariants)), result.Facts["dungeonUpcomingPets"]);
        Assert.Equal(sources.Count(pet => pet.Sources.Any(source => source.HasUnconfirmedVariants)), result.Facts["dungeonUnconfirmedPets"]);
        Assert.False(network.Running);
        Assert.All(result.Facts.Where(pair => pair.Key.StartsWith("dungeon", StringComparison.Ordinal)),
            pair => Assert.IsType<int>(pair.Value));
    }

    [Fact]
    public void MerchantSourceProjectsPetRowCountWithoutStartingReception()
    {
        var settings = new SettingsService();
        settings.Current.LootTrackingEnabled = true;
        settings.Current.MerchantOverlayEnabled = true;
        var progress = new ProgressService();
        using var network = new NetworkLootService(progress);
        using var merchant = new MerchantService(network, progress);
        var contributors = DiagnosticContributors.Create(new ExistingOnlyProvider(settings, network, merchant));
        var result = contributors.Single(contributor => contributor.FeatureIds.Contains("merchant")).Collect("merchant");
        Assert.Equal(DiagnosticStatus.Waiting, result.Status);
        Assert.Equal(false, result.Facts["hasOfferSnapshot"]);
        Assert.Null(result.Facts["offerCount"]);
        Assert.Equal(0, result.Facts["petRowCount"]);
        Assert.False(network.Running);
        settings.Current.LootTrackingEnabled = false;
        Assert.Equal(DiagnosticStatus.Disabled, contributors.Single(contributor => contributor.FeatureIds.Contains("merchant"))
            .Collect("merchant").Status);
    }

    [Fact]
    public void OverlayConfigurationDoesNotClaimRenderingUntilTheHostHasObservedIt()
    {
        var settings = new SettingsService();
        settings.Current.OverlayEnabled = true;
        var runtime = new DiagnosticOverlayRuntime();
        var contributors = DiagnosticContributors.Create(new ExistingOnlyProvider(settings, runtime));
        var contributor = contributors.Single(item => item.FeatureIds.Contains("overlay-loot"));
        var unknown = contributor.Collect("overlay-loot");
        Assert.Equal(DiagnosticStatus.Waiting, unknown.Status);
        Assert.Null(unknown.Facts["nativeVisible"]);
        runtime.Observe("loot", visible: false, handleCreated: true, disposed: false);
        var observed = contributor.Collect("overlay-loot");
        Assert.Equal(DiagnosticStatus.Healthy, observed.Status);
        Assert.Equal(false, observed.Facts["nativeVisible"]);
        runtime.Observe("loot", visible: false, handleCreated: true, disposed: true);
        Assert.Equal(DiagnosticStatus.Error, contributor.Collect("overlay-loot").Status);
        settings.Current.OverlayEnabled = false;
        Assert.Equal(DiagnosticStatus.Disabled, contributor.Collect("overlay-loot").Status);
    }

    [Fact]
    public void AnOverlayThatIgnoresTheRecordingSettingIsNoLongerHealthy()
    {
        var settings = new SettingsService();
        settings.Current.OverlayEnabled = true;
        var runtime = new DiagnosticOverlayRuntime(); var refusals = new CaptureRefusals();
        runtime.Observe("loot", visible: true, handleCreated: true, disposed: false);
        var contributor = DiagnosticContributors.Create(new ExistingOnlyProvider(settings, runtime, refusals))
            .Single(item => item.FeatureIds.Contains("overlay-loot"));
        Assert.Equal(DiagnosticStatus.Healthy, contributor.Collect("overlay-loot").Status);
        refusals.Add(2);
        var refused = contributor.Collect("overlay-loot");
        Assert.Equal(DiagnosticStatus.Warning, refused.Status);
        Assert.Equal(2, refused.Facts["recordingSettingRefusedWindows"]);
    }

    private sealed class ExistingOnlyProvider(params object[] instances) : IServiceProvider
    {
        public int Reads { get; private set; }
        public object? GetService(Type serviceType)
        {
            Reads++;
            return instances.FirstOrDefault(serviceType.IsInstanceOfType);
        }
    }
}
