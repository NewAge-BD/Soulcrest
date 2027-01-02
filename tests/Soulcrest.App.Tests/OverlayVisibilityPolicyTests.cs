using System.Text.Json;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

[Collection("Settings file")]
public sealed class OverlayVisibilityPolicyTests : IDisposable
{
    private readonly byte[]? _backup = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;
    private readonly string _language = UiText.Language;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MigrationRetainsLayoutAndPreferencesAndEnablesAllBossContexts(bool followMinimap)
    {
        var old = new AppSettings
        {
            SettingsRevision = 4, EventTimelineFollowMinimap = followMinimap,
            TimerOverlayShowWorldMap = false, TimerOverlayShowMenu = true, TimerOverlayShowInstances = false,
            OverlayX = -1720, OverlayY = 235, OverlayScale = 1.2,
            BossOverlayVisible = false, BossOverlayEnabled = false, TimerOverlayTimerIds = [],
            OverlayHotkeys = new() { ["boss.toggle"] = new(0x42, 3) }
        };
        JsonFile.Save(AppPaths.SettingsFile, old);
        var service = new SettingsService();
        var current = service.Current;
        Assert.Equal(5, current.SettingsRevision);
        Assert.Equal(new(), OverlayVisibilityPolicy.Get(current, "boss"));
        Assert.Equal(new(), OverlayVisibilityPolicy.Get(current, "notifications"));
        Assert.Equal(new(), OverlayVisibilityPolicy.Get(current, "genus-insight"));
        Assert.Equal(new(false, false, false, false), OverlayVisibilityPolicy.Get(current, "loot"));
        Assert.Equal(new(false, false, false, false), OverlayVisibilityPolicy.Get(current, "leveling"));
        Assert.Equal(new(true, !followMinimap, true, !followMinimap), OverlayVisibilityPolicy.Get(current, "event-timeline"));
        Assert.Equal(new(false, true, false, true), OverlayVisibilityPolicy.Get(current, "alerts"));
        Assert.Equal((-1720, 235, 1.2), (current.OverlayX, current.OverlayY, current.OverlayScale));
        Assert.False(current.BossOverlayVisible);
        Assert.False(current.BossOverlayEnabled);
        Assert.Empty(current.TimerOverlayTimerIds!);
        Assert.Equal(new OverlayHotkey(0x42, 3), current.OverlayHotkeys["boss.toggle"]);
        service.Update(_ => { });
        Assert.Equal(JsonSerializer.Serialize(current.OverlayVisibility),
            JsonSerializer.Serialize(new SettingsService().Current.OverlayVisibility));
    }

    [Theory]
    [InlineData("boss")]
    [InlineData("genus-insight")]
    public void PartialNewPoliciesPreserveExplicitFalseValuesAndFillMissingEntries(string id)
    {
        JsonFile.Save(AppPaths.SettingsFile, new AppSettings
        {
            SettingsRevision = 5,
            OverlayVisibility = new() { [id] = new(false, false, false, false) }
        });
        var service = new SettingsService();
        var current = service.Current;
        Assert.Equal(new(false, false, false, false), current.OverlayVisibility[id]);
        Assert.Equal(OverlayRegistry.All.Count(item => item.CanPlace), current.OverlayVisibility.Count);
        Assert.Equal(OverlayRegistry.All.Where(item => item.CanPlace).Select(item => item.Id).Order(), current.OverlayVisibility.Keys.Order());
        Assert.Equal(new(), current.OverlayVisibility["notifications"]);
        if (id != "genus-insight") Assert.Equal(new(), current.OverlayVisibility["genus-insight"]);
        service.Update(_ => { });
        Assert.Equal(new(false, false, false, false), new SettingsService().Current.OverlayVisibility[id]);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, false, false, false)]
    public void StoppedTrackingIgnoresAllStaleContextFlags(bool found, bool world, bool menu, bool instance)
    {
        Assert.False(OverlayVisibilityPolicy.IsSuppressed(new(false, false, false, false),
            new(false, found, world, menu, instance)));
    }

    [Theory]
    [InlineData("boss")]
    [InlineData("notifications")]
    [InlineData("genus-insight")]
    public void BossBannerGenusAndCraftingAreIndependentlyVisibleInEveryContextByDefault(string id)
    {
        var settings = new AppSettings();
        var before = JsonSerializer.Serialize(settings);
        for (var bits = 0; bits < 16; bits++)
            Assert.False(OverlayVisibilityPolicy.IsSuppressed(settings, id,
                new(true, (bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0)));
        Assert.Equal(before, JsonSerializer.Serialize(settings));
    }

    [Fact]
    public void InstanceWithoutMinimapUsesItsOwnPermissionAndOptionalMissingMinimapRestriction()
    {
        var context = new OverlayContext(true, false, false, false, true);
        Assert.False(OverlayVisibilityPolicy.IsSuppressed(new(true, false, true, true), context));
        Assert.True(OverlayVisibilityPolicy.IsSuppressed(new(true, false, true, false), context));
        Assert.True(OverlayVisibilityPolicy.IsSuppressed(new(true, false, false, true), context));
        Assert.True(OverlayVisibilityPolicy.IsSuppressed(new(true, false, true, true), context with { EscMenuOpen = true }));
        Assert.False(OverlayVisibilityPolicy.IsSuppressed(new(true, true, true, true), context with { EscMenuOpen = true }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SuspendedVisualObservationUsesOnlyTheConfirmedInstancePermission(bool trackingRunning)
    {
        var allowInstanceOnly = new OverlayVisibilityRules(false, false, true, false);
        for (var flags = 0; flags < 8; flags++)
        {
            var context = new OverlayContext(trackingRunning, (flags & 1) != 0, (flags & 2) != 0,
                (flags & 4) != 0, true, true) { VisualObservationSuspended = true };
            Assert.False(OverlayVisibilityPolicy.IsSuppressed(allowInstanceOnly, context));
            Assert.True(OverlayVisibilityPolicy.IsSuppressed(allowInstanceOnly with { Instances = false }, context));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public void UnobservedVisualFlagsCannotInventAnInstanceOrMenu(bool? networkInstance)
    {
        var context = new OverlayContext(true, false, true, true, true, networkInstance)
            { VisualObservationSuspended = true };
        Assert.False(OverlayVisibilityPolicy.IsSuppressed(new(false, false, false, false), context));
    }

    [Fact]
    public void WorldMapAndMenuAndInstanceRequireEachOfTheirPermissions()
    {
        var context = new OverlayContext(true, false, true, true, true);
        Assert.False(OverlayVisibilityPolicy.IsSuppressed(new(true, true, true, false), context));
        Assert.True(OverlayVisibilityPolicy.IsSuppressed(new(false, true, true, true), context));
        Assert.True(OverlayVisibilityPolicy.IsSuppressed(new(true, false, true, true), context));
        Assert.True(OverlayVisibilityPolicy.IsSuppressed(new(true, true, false, true), context));
    }

    [Fact]
    public void MissingMinimapOutsideAnInstanceIsAlsoAMenuAndDoesNotWritePreferences()
    {
        var rules = new OverlayVisibilityRules(true, false, true, true);
        Assert.True(OverlayVisibilityPolicy.IsSuppressed(rules, new(true, false, false, false, false)));
        Assert.False(OverlayVisibilityPolicy.IsSuppressed(rules, new(true, true, false, false, false)));
        Assert.True(OverlayVisibilityPolicy.IsSuppressed(rules with { Menu = true, MissingMinimap = false },
            new(true, false, false, false, false)));
    }

    [Theory] // world map, ESC menu, other window -> hidden by the rules for world map, menu, missing minimap
    [InlineData(false, false, false, false, false, false)]
    [InlineData(true, false, false, true, false, false)]
    [InlineData(false, true, false, false, true, true)]
    [InlineData(false, false, true, false, true, true)]
    public void WithoutTrackingTheMenuCheckAppliesTheSameRulesAlsoInInstances(bool map, bool esc, bool window, bool byMap, bool byMenu, bool byMinimap)
    {
        foreach (var instance in new bool?[] { null, false, true })
            foreach (var suspended in new[] { false, true })
            {
                var context = OverlayContext.FromMenuCheck(new(map, esc, window), instance == true, instance) with { VisualObservationSuspended = suspended };
                Assert.False(OverlayVisibilityPolicy.IsSuppressed(new(), context));
                Assert.Equal(byMap, OverlayVisibilityPolicy.IsSuppressed(new(WorldMap: false), context));
                Assert.Equal(byMenu, OverlayVisibilityPolicy.IsSuppressed(new(Menu: false), context));
                Assert.Equal(byMinimap, OverlayVisibilityPolicy.IsSuppressed(new(MissingMinimap: false), context));
                Assert.Equal(instance == true, OverlayVisibilityPolicy.IsSuppressed(new(Instances: false), context));
            }
    }

    [Fact]
    public void OnlySwitchedOnHudsWithARuleForMapMenuOrMinimapNeedALook()
    {
        var settings = new AppSettings();
        foreach (var item in OverlayRegistry.All.Where(item => item.CanPlace)) settings.OverlayVisibility[item.Id] = new(Instances: false);
        Assert.False(OverlayVisibilityPolicy.NeedsView(settings));
        OverlayRegistry.SetEnabled(settings, "leveling", true);
        foreach (var rules in new OverlayVisibilityRules[] { new(WorldMap: false), new(Menu: false), new(MissingMinimap: false) })
        {
            settings.OverlayVisibility["leveling"] = rules;
            Assert.True(OverlayVisibilityPolicy.NeedsView(settings));
        }
        OverlayRegistry.SetEnabled(settings, "leveling", false);
        Assert.False(OverlayVisibilityPolicy.NeedsView(settings));
    }

    [Theory]
    [InlineData("foreground", false, true)]
    [InlineData("foreground", true, false)]
    [InlineData("always", false, false)]
    [InlineData("always", true, false)]
    public void SharedForegroundPreferenceIsIndependentOfMapTracking(string mode, bool foreground, bool suppressed)
    {
        var settings = new AppSettings { OverlayShowMode = mode };
        Assert.Equal(suppressed, OverlayVisibilityPolicy.IsForegroundSuppressed(settings, foreground));
        Assert.False(OverlayVisibilityPolicy.IsSuppressed(settings, "boss", new(false, false, false, false, false)));
        Assert.False(OverlayVisibilityPolicy.IsSuppressed(settings, "notifications", new(true, false, true, true, true)));
    }

    [Theory]
    [InlineData("{}", "foreground")]
    [InlineData("{\"OverlayShowMode\":null}", "foreground")]
    [InlineData("{\"OverlayShowMode\":\"invalid\"}", "foreground")]
    [InlineData("{\"OverlayShowMode\":\"always\"}", "always")]
    public void OldAndInvalidSettingsDefaultToForegroundWhileAlwaysSurvivesRestart(string json, string expected)
    {
        File.WriteAllText(AppPaths.SettingsFile, json);
        var settings = new SettingsService();
        Assert.Equal(expected, settings.Current.OverlayShowMode);
        settings.Update(_ => { });
        Assert.Equal(expected, new SettingsService().Current.OverlayShowMode);
    }

    public void Dispose()
    {
        if (_backup is null) File.Delete(AppPaths.SettingsFile); else File.WriteAllBytes(AppPaths.SettingsFile, _backup);
        UiText.Language = _language;
    }
}
