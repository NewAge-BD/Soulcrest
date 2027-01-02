using System.Runtime.InteropServices;
using OpenCvSharp;
using Soulcrest.App.Capture;
using Soulcrest.App.Network;
using Soulcrest.App.Overlay;
using Soulcrest.App.Services;
using Xunit;
using Point = System.Drawing.Point;

namespace Soulcrest.App.Tests;

public sealed class MinimapButtonsLayoutTests
{
    public static TheoryData<int, int, double> Windows()
    {
        var data = new TheoryData<int, int, double>();
        foreach (var (width, height) in new[] { (1920, 1080), (2560, 1440), (3440, 1440), (3840, 2160) })
            foreach (var size in new[] { .9375, 1, 1.0625, 1.125, 1.25 }) data.Add(width, height, size);
        return data;
    }

    [Theory] // All five UI sizes, 16:9 and 21:9, on a monitor left of the main one.
    [MemberData(nameof(Windows))]
    public void TheButtonsSitInTheLowerLeftCornerAndGrowWithTheGame(int width, int height, double size)
    {
        var control = height / 1440.0 * size;
        var window = new Rectangle(-width, 40, width, height);
        var minimap = Rectangle.FromLTRB(window.Right - (int)(444 * control), window.Top + (int)(94 * control), window.Right, window.Top + (int)(581 * control));
        var layout = MinimapButtonsLayout.Create(minimap, window, control, null)!;
        var button = 32 * control / .9375;
        Assert.InRange(layout.Tracking.Width, button - 1, button + 1);
        Assert.Equal(layout.Tracking.Width, layout.Tracking.Height);
        Assert.InRange(layout.Bounds.Left - minimap.Left, 8 * control, 9 * control + 1);
        Assert.InRange(minimap.Bottom - layout.Bounds.Bottom, 1, 4 * control + 1);
        Assert.True(minimap.Contains(layout.Bounds));
        Assert.True(layout.Tracking.Right < layout.BossRush.Left && layout.BossRush.Right < layout.Routes.Left && layout.Routes.Right < layout.Progression.Left);
        Assert.Equal(layout.Bounds.Width, layout.Progression.Right);

        var open = MinimapButtonsLayout.Create(minimap, window, control, 20)!;
        Assert.Equal(MinimapButtonsLayout.MaximumRows, open.VisibleRows);
        Assert.True(window.Contains(open.Bounds));
        var moved = open.Tracking; moved.Offset(open.Bounds.Location);
        Assert.Equal(new Rectangle(layout.Bounds.Location, layout.Tracking.Size), moved); // the buttons stay where they are
        Assert.True(open.Menu.Bottom < open.Tracking.Top);
    }

    [Theory] // The picture of 2026-10-03 (390 x 300 units, 116 from the top) shows the smallest known minimap; its clock starts 110 units before the right edge.
    [MemberData(nameof(Windows))]
    public void TheButtonsLeaveTheClockOfTheGameFreeAndTheirMenuStaysInTheWindow(int width, int height, double size)
    {
        var (control, unit) = (height / 1440.0 * size, .8 * height / 1440 * size);
        var window = new Rectangle(-width, 40, width, height);
        Rectangle Minimap(double left, double top, double across, double down) => new(window.Left + (int)left, window.Top + (int)top, (int)(across * unit), (int)(down * unit));
        var small = Minimap(width - 425 * unit, 157 * unit, 390, 259);
        Assert.True(MinimapButtonsLayout.Create(small, window, control, null)!.Bounds.Right < small.Right - 110 * unit);
        foreach (var minimap in new[] { small, Minimap(width - 555 * unit, 117 * unit, 555, 609), Minimap(0, 41 * unit, 390, 259),
            Minimap(0, height - 259 * unit, 390, 259), Minimap(width - 390 * unit, height - 259 * unit, 390, 259) })
        {
            var closed = MinimapButtonsLayout.Create(minimap, window, control, null)!;
            var open = MinimapButtonsLayout.Create(minimap, window, control, null, progression: true)!;
            Assert.True(window.Contains(open.Bounds));
            Assert.False(open.Menu.IntersectsWith(Rectangle.Union(open.Tracking, open.Progression)));
            // The buttons stay where they are, whether the menu opens above or below them.
            Assert.Equal(closed.Bounds.Location, new Point(open.Bounds.X + open.Tracking.X, open.Bounds.Y + open.Tracking.Y));
        }
    }

    [Fact]
    public void EveryChoiceOfTheProgressionModeHasItsOwnPlace()
    {
        var layout = MinimapButtonsLayout.Create(new(2144, 88, 416, 457), new(0, 0, 2560, 1440), .9375, null, progression: true)!;
        var inside = new RectangleF(0, 0, MinimapProgressionMenu.Width, MinimapProgressionMenu.Height);
        var places = Enumerable.Range(0, ProgressionMode.Choices.Count).Select(MinimapProgressionMenu.Place).Append(MinimapProgressionMenu.Switch).ToArray();
        for (var i = 0; i < places.Length; i++)
        {
            Assert.True(inside.Contains(places[i]));
            Assert.All(places.Take(i), other => Assert.False(other.IntersectsWith(places[i])));
            var point = new Point((int)(layout.Menu.X + places[i].X + places[i].Width / 2), (int)(layout.Menu.Y + places[i].Y + places[i].Height / 2));
            Assert.Equal(i < places.Length - 1 ? new MinimapButtonsHit(MinimapButtonsPart.Choice, i) : new(MinimapButtonsPart.Switch), layout.Hit(point, 0, 0));
        }
        Assert.Equal(new(MinimapButtonsPart.Menu), layout.Hit(new(layout.Menu.X + 20, layout.Menu.Y + 8), 0, 0));
    }

    [Fact]
    public void EveryPlaceHasOneMeaningAndTheGapsBelongToTheGame()
    {
        var (window, minimap) = (new Rectangle(0, 0, 2560, 1440), new Rectangle(2144, 88, 416, 457));
        var layout = MinimapButtonsLayout.Create(minimap, window, .9375, 12)!;
        static Point Centre(RectangleF area) => new((int)(area.X + area.Width / 2), (int)(area.Y + area.Height / 2));
        Assert.Equal(MinimapButtonsPart.Tracking, layout.Hit(Centre(layout.Tracking), 12, 0).Part);
        Assert.Equal(MinimapButtonsPart.BossRush, layout.Hit(Centre(layout.BossRush), 12, 0).Part);
        Assert.Equal(MinimapButtonsPart.Routes, layout.Hit(Centre(layout.Routes), 12, 0).Part);
        Assert.Equal(MinimapButtonsPart.Progression, layout.Hit(Centre(layout.Progression), 12, 0).Part);
        Assert.Equal(default, layout.Hit(new(layout.Tracking.Right + 3, layout.Tracking.Top + 5), 12, 0));
        Assert.Equal(new(MinimapButtonsPart.Row, 5), layout.Hit(Centre(layout.Row(2)), 12, 3));
        Assert.Equal(new(MinimapButtonsPart.Menu), layout.Hit(new(layout.Menu.X + 20, layout.Menu.Y + 8), 12, 0));
        Assert.Equal(new(MinimapButtonsPart.Scrollbar), layout.Hit(new(layout.Menu.Right - 3, layout.Menu.Y + 100), 12, 0));
        var empty = MinimapButtonsLayout.Create(minimap, window, .9375, 0)!;
        Assert.Equal(1, empty.VisibleRows);
        Assert.Equal(new(MinimapButtonsPart.Menu), empty.Hit(Centre(empty.Row(0)), 0, 0));
    }

    [Fact]
    public void WithoutRoomThereAreNoButtons()
    {
        var window = new Rectangle(0, 0, 2560, 1440);
        Assert.Null(MinimapButtonsLayout.Create(new(2400, 100, 80, 80), window, 1, null));
        Assert.Null(MinimapButtonsLayout.Create(new(2700, 100, 416, 457), window, 1, null));
        Assert.Null(MinimapButtonsLayout.Create(new(2000, 100, 416, 457), window, double.NaN, null));
    }

    [Fact]
    public void EveryStateLooksDifferentAndOnlyTheButtonsTakeTheMouse()
    {
        using var renderer = new MinimapButtonsRenderer(null);
        var layout = MinimapButtonsLayout.Create(new(2144, 88, 416, 457), new(0, 0, 2560, 1440), .9375, null)!;
        var off = new MinimapButtonsPicture(layout, new(MinimapTrackingState.Off, false, false, false), null, 0, default, default, "en");
        MinimapButtonsPicture[] pictures = [off, off with { State = new(MinimapTrackingState.Searching, false, false, false) },
            off with { State = new(MinimapTrackingState.Found, false, false, false) }, off with { State = new(MinimapTrackingState.Off, true, false, false) },
            off with { State = new(MinimapTrackingState.Off, false, true, false) }, off with { State = new(MinimapTrackingState.Off, false, false, true) },
            off with { Hover = new(MinimapButtonsPart.Progression) }, off with { Hover = new(MinimapButtonsPart.Tracking) },
            off with { Hover = new(MinimapButtonsPart.Tracking), Pressed = new(MinimapButtonsPart.Tracking) }];
        var seen = new HashSet<string>();
        foreach (var picture in pictures)
        {
            using var image = renderer.Render(picture);
            Assert.Equal(layout.Bounds.Size, image.Size);
            Assert.True(image.GetPixel(2, 2).A > 100); // a fully transparent pixel would pass the click to the game
            Assert.Equal(0, image.GetPixel(layout.Tracking.Right + 3, 5).A);
            Assert.True(seen.Add(Hash(image)));
        }
        MinimapRoute[] routes = [new("a", "Ore loop", "#facc15", 24, false, false), new("b", new string('W', 80), "#4ade80", 31, true, true)];
        var open = MinimapButtonsLayout.Create(new(2144, 88, 416, 457), new(0, 0, 2560, 1440), .9375, 2)!;
        var menu = off with { Layout = open, Routes = routes };
        Assert.True(menu.Same(menu with { Routes = [.. routes] }));
        Assert.False(menu.Same(menu with { Routes = [routes[0], routes[1] with { Running = false }] }));
        foreach (var picture in new[] { menu, menu with { Language = "de" }, menu with { Hover = new(MinimapButtonsPart.Row, 0) }, menu with { Hover = new(MinimapButtonsPart.Row, 1) }, menu with { Routes = [] } })
        {
            using var image = renderer.Render(picture);
            Assert.True(seen.Add(Hash(image)));
        }
    }

    [Fact]
    public void EveryChoiceIsVisibleInTheMenuAndEqualOnesNeedNoNewPicture()
    {
        using var renderer = new MinimapButtonsRenderer(null);
        var layout = MinimapButtonsLayout.Create(new(2144, 88, 416, 457), new(0, 0, 2560, 1440), .9375, null, progression: true)!;
        var (off, all) = (new ProgressionOptions(false, 0), (1 << ProgressionMode.Choices.Count) - 1);
        var menu = new MinimapButtonsPicture(layout, new(MinimapTrackingState.Off, false, false, false), null, 0, default, default, "en", new ProgressionOptions(false, all));
        var pictures = Enumerable.Range(0, ProgressionMode.Choices.Count).Select(i => menu with { Progression = new(false, all & ~(1 << i)) })
            .Concat([menu, menu with { Progression = off }, menu with { Progression = new(true, all) }, menu with { Language = "de" }, menu with { Progression = new(false, all & ~(0b1111 << 3)) },
                menu with { Hover = new(MinimapButtonsPart.Choice, 4) }, menu with { Hover = new(MinimapButtonsPart.Switch) },
                menu with { Hover = new(MinimapButtonsPart.Switch), Pressed = new(MinimapButtonsPart.Switch) }]).ToArray();
        var seen = new HashSet<string>();
        foreach (var picture in pictures)
        {
            using var image = renderer.Render(picture);
            Assert.True(seen.Add(Hash(image)));
            Assert.Single(pictures, other => other.Same(picture with { Progression = picture.Progression!.Value with { } }));
        }
        // Without pets their choices rest, the targets and the switch do not.
        var place = MinimapProgressionMenu.Place(4);
        var point = new Point((int)(layout.Menu.X + place.X + 20), (int)(layout.Menu.Y + place.Y + 10));
        Assert.Equal(new(MinimapButtonsPart.Choice, 4), menu.Hit(point, 0));
        Assert.Equal(new(MinimapButtonsPart.Menu), (menu with { Progression = new(false, all & ~1) }).Hit(point, 0));
    }

    private static string Hash(Bitmap image)
    {
        var data = image.LockBits(new(Point.Empty, image.Size), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            var bytes = new byte[data.Stride * data.Height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        }
        finally { image.UnlockBits(data); }
    }
}

[Collection("Settings file")]
public sealed class MinimapButtonsServiceTests
{
    [Fact]
    public void TheCrosshairEndsAndResumesTheTracking()
    {
        using var f = new Fixture();
        Assert.Equal(MinimapTrackingState.Off, f.Buttons.State.Tracking);
        f.Buttons.ToggleTracking();
        Assert.True(f.Tracking.Running); Assert.True(f.Settings.Current.MapTrackingActive);
        Assert.Equal(MinimapTrackingState.Searching, f.Buttons.State.Tracking);
        f.Tracking.Found = true; f.Report();
        Assert.Equal(MinimapTrackingState.Found, f.Buttons.State.Tracking);
        f.Buttons.ToggleTracking();
        Assert.False(f.Tracking.Running); Assert.False(f.Settings.Current.MapTrackingActive);
        Assert.Equal(MinimapTrackingState.Off, f.Buttons.State.Tracking);
    }

    [Fact]
    public void OneClickStartsATrackingThatEndedOnAnError()
    {
        using var f = new Fixture();
        f.Buttons.ToggleTracking();
        f.Tracking.Running = false; f.Report(); // as the loop leaves it after an error
        Assert.Equal(MinimapTrackingState.Off, f.Buttons.State.Tracking);
        f.Buttons.ToggleTracking();
        Assert.True(f.Tracking.Running);
        Assert.Equal(MinimapTrackingState.Searching, f.Buttons.State.Tracking);
    }

    [Fact]
    public void TheBossHeadSwitchesOnlyBossRushAndStartsItsSource()
    {
        using var f = new Fixture();
        f.Settings.Update(s => (s.BossRushShowOlderSpawns, s.BossRushOnlyUniqueGearBosses, s.BossRushOnlyAlertBosses) = (true, true, false));
        f.Buttons.ToggleBossRush();
        Assert.True(f.Settings.Current.BossRushEnabled); Assert.True(f.Buttons.State.BossRush);
        Assert.Equal(1, f.Source.Starts);
        f.Buttons.ToggleBossRush();
        Assert.False(f.Settings.Current.BossRushEnabled);
        Assert.True(f.Source.Running); // the network source serves the other trackers too
        Assert.Equal((true, true, false), (f.Settings.Current.BossRushShowOlderSpawns, f.Settings.Current.BossRushOnlyUniqueGearBosses, f.Settings.Current.BossRushOnlyAlertBosses));
        Assert.False(f.Tracking.Running);
    }

    [Fact]
    public void TheProgressionModeStartsWithTheTrackingItNeedsAndKeepsItsSettings()
    {
        using var f = new Fixture();
        f.Settings.Update(s => (s.ProgressionGoal, s.ProgressionPetsHighestDensity, s.ProgressionPetGenera) = (30, true, ["varian"]));
        var before = f.Buttons.Progression;
        f.Buttons.ToggleProgression();
        Assert.True(f.Settings.Current.ProgressionEnabled); Assert.True(f.Buttons.State.Progression);
        Assert.True(f.Tracking.Running); // the nearest target needs the player's position
        Assert.Equal(before with { Enabled = true }, f.Buttons.Progression);
        f.Buttons.ToggleProgression();
        Assert.False(f.Settings.Current.ProgressionEnabled); Assert.False(f.Buttons.State.Progression);
        Assert.True(f.Tracking.Running); // it serves more than this mode
        f.Buttons.ToggleTracking();
        f.Buttons.ChooseProgression(0);
        Assert.False(f.Tracking.Running); // a setting alone starts nothing
        Assert.Equal(0, f.Source.Starts);
    }

    [Fact]
    public void EveryChoiceChangesExactlyItsSettingAndIsSaved()
    {
        using var f = new Fixture();
        for (var i = 0; i < ProgressionMode.Choices.Count; i++)
        {
            var (before, choice) = (f.Buttons.Progression, ProgressionMode.Choices[i]);
            f.Buttons.ChooseProgression(i);
            var after = f.Buttons.Progression;
            if (choice.Group == ProgressionGroup.Goal)
            {
                Assert.True(after.Has(i)); Assert.Equal(1, after.Count(ProgressionGroup.Goal)); Assert.Equal(choice.Id, ProgressionMode.GoalOf(f.Settings.Current));
                f.Buttons.ChooseProgression(i); // one goal is always chosen
                Assert.Equal(after, f.Buttons.Progression);
            }
            else
            {
                Assert.Equal(before.Chosen ^ 1 << i, after.Chosen);
                f.Buttons.ChooseProgression(i);
                Assert.Equal(before, f.Buttons.Progression);
                f.Buttons.ChooseProgression(i);
            }
            Assert.Equal(f.Buttons.Progression, ProgressionOptions.Of(new SettingsService().Current));
        }
        Assert.Equal(["dungeon", "stronghold"], f.Settings.Current.ProgressionKinds);
        Assert.Empty(f.Settings.Current.ProgressionPetGenera);
        Assert.False(f.Settings.Current.ProgressionEnabled);
    }

    [Fact]
    public void AnOwnRouteRunsOnRepeatUntilItIsClickedAgain()
    {
        using var f = new Fixture();
        Assert.Equal(["ore", "herbs"], f.Buttons.Routes().Select(route => route.Id)); // no leveling or other shipped routes
        f.Buttons.ToggleRoute("ore");
        Assert.Equal((true, true), Of("ore"));
        Assert.Contains("ore", f.Targets.ActiveRoutes);
        Assert.True(f.Buttons.State.RouteRunning);
        Assert.True(f.Tracking.Running); // the route needs the player's position
        f.Buttons.ToggleRoute("herbs");
        Assert.Equal((false, false), Of("ore"));
        Assert.Equal((true, true), Of("herbs"));
        Assert.Equal(["herbs"], f.Targets.ActiveRoutes);
        f.Buttons.ToggleRoute("herbs");
        Assert.Equal((false, false), Of("herbs"));
        Assert.Empty(f.Targets.Targets); // hidden again
        Assert.False(f.Buttons.State.RouteRunning);
        f.Buttons.ToggleRoute("episode"); f.Buttons.ToggleRoute("unknown");
        Assert.Empty(f.Targets.ActiveRoutes);
        (bool, bool) Of(string id) { var route = f.Buttons.Routes().Single(route => route.Id == id); return (route.Running, route.Repeat); }
    }

    [Fact]
    public void RepeatedReportsWithoutAVisibleChangeStaySilent()
    {
        using var f = new Fixture();
        f.Buttons.ToggleTracking();
        var changes = 0;
        f.Buttons.Changed += () => changes++;
        for (var i = 0; i < 50; i++) f.Report();
        f.Settings.Update(s => s.OverlayX++);
        f.Targets.SetRouteColor("ore", "#f472b6");
        Assert.Equal(0, changes);
        f.Tracking.Found = true;
        for (var i = 0; i < 50; i++) f.Report();
        Assert.Equal(1, changes);
    }

    [Fact]
    public Task ClicksWorkWithoutFocusAndEqualMessagesDrawNothing() => RunOnSta(() =>
    {
        using var f = new Fixture();
        var active = GetForegroundWindow();
        using var form = f.Form();
        form.Start(); Pump();
        Assert.True(form.Visible);
        var layout = form.Picture!.Layout;
        Assert.Equal(layout.Bounds, form.Bounds);
        Click(form, layout.Tracking);
        Assert.True(f.Tracking.Running);
        Click(form, layout.BossRush);
        Assert.True(f.Settings.Current.BossRushEnabled);
        Assert.Equal(new(MinimapTrackingState.Searching, true, false, false), form.Picture!.State);

        var drawn = form.Drawn;
        for (var i = 0; i < 50; i++) { f.Report(); f.Settings.Update(s => s.OverlayX++); form.WatchGame(); Pump(); }
        f.Targets.SetRouteColor("ore", "#f472b6"); Pump(); // the menu is closed
        Assert.Equal(drawn, form.Drawn);

        // Pressing on one button and releasing on another does nothing.
        SendMessage(form.Handle, 0x0201, 1, At(layout.Tracking)); SendMessage(form.Handle, 0x0202, 0, At(layout.BossRush)); Pump();
        Assert.True(f.Tracking.Running); Assert.True(f.Settings.Current.BossRushEnabled);
        Assert.Equal(active, GetForegroundWindow());
    });

    [Fact]
    public Task ThePickaxeOpensTheRoutesAndAClickBesideThemCloses() => RunOnSta(() =>
    {
        using var f = new Fixture();
        using var form = f.Form();
        form.Start(); Pump();
        var closed = form.Bounds;
        Click(form, form.Picture!.Layout.Routes);
        Assert.Equal(MinimapButtonsPart.Routes, form.MenuShown);
        Assert.Equal(["ore", "herbs"], form.Picture!.Routes!.Select(route => route.Id));
        Assert.Equal((closed.Left, closed.Bottom), (form.Bounds.Left, form.Bounds.Bottom));
        Click(form, form.Picture.Layout.Row(0));
        Assert.Equal(["ore"], f.Targets.ActiveRoutes);
        Assert.Equal(MinimapButtonsPart.Routes, form.MenuShown); // the lit row is the answer to the click
        Assert.True(form.Picture!.Routes![0].Running); Assert.True(form.Picture.State.RouteRunning);
        form.WatchMenu(new(form.Left + 5, form.Top + 40), mouseDown: true);
        Assert.Equal(MinimapButtonsPart.Routes, form.MenuShown);
        form.WatchMenu(new(form.Right + 200, form.Top), mouseDown: false);
        Assert.Equal(MinimapButtonsPart.Routes, form.MenuShown);
        form.WatchMenu(new(form.Right + 200, form.Top), mouseDown: true);
        Assert.Equal(MinimapButtonsPart.None, form.MenuShown);
        Assert.Equal(closed, form.Bounds);
        Assert.Contains("ore", f.Targets.ActiveRoutes); // closing the menu does not end the route
    });

    [Fact]
    public Task TheCrestOpensTheSettingsAndOnlyTheirButtonSwitchesTheMode() => RunOnSta(() =>
    {
        using var f = new Fixture();
        using var form = f.Form();
        form.Start(); Pump();
        var closed = form.Bounds;
        RightClick(form, form.Picture!.Layout.Progression);
        Assert.Equal(MinimapButtonsPart.None, form.MenuShown);
        Click(form, form.Picture!.Layout.Progression);
        Assert.Equal(MinimapButtonsPart.Progression, form.MenuShown);
        Assert.Equal((false, true), (f.Buttons.Window.RouteMenu, f.Buttons.Window.ProgressionMenu));
        Assert.False(f.Settings.Current.ProgressionEnabled);
        Click(form, InMenu(form, MinimapProgressionMenu.Place(1))); // Sealed Dungeons
        Assert.Equal(["pets", "dungeon"], f.Settings.Current.ProgressionKinds);
        Assert.False(f.Settings.Current.ProgressionEnabled); // a setting does not start the mode
        Assert.True(form.Picture!.Progression!.Value.Has(1));
        RightClick(form, InMenu(form, MinimapProgressionMenu.Switch));
        Assert.False(f.Settings.Current.ProgressionEnabled);
        Click(form, InMenu(form, MinimapProgressionMenu.Switch));
        Assert.True(f.Settings.Current.ProgressionEnabled); Assert.True(f.Tracking.Running);
        Assert.Equal(MinimapButtonsPart.Progression, form.MenuShown); // like the list of routes: the lit button is the answer
        Assert.True(form.Picture!.State.Progression); Assert.True(form.Picture.Progression!.Value.Enabled);
        Click(form, form.Picture.Layout.Progression);
        Assert.Equal(MinimapButtonsPart.None, form.MenuShown);
        Assert.Equal(closed, form.Bounds);
        Assert.True(form.Picture!.State.Progression); // lit with the menu closed too
        Click(form, form.Picture.Layout.Progression);
        Click(form, InMenu(form, MinimapProgressionMenu.Switch));
        Assert.False(f.Settings.Current.ProgressionEnabled);
        form.WatchMenu(new(form.Right + 200, form.Top), mouseDown: true);
        Assert.Equal(MinimapButtonsPart.None, form.MenuShown);
        Assert.Equal(closed, form.Bounds);
    });

    [Fact]
    public Task OnlyOneMenuIsOpen() => RunOnSta(() =>
    {
        using var f = new Fixture();
        using var form = f.Form();
        form.Start(); Pump();
        Click(form, form.Picture!.Layout.Routes);
        Click(form, form.Picture!.Layout.Progression);
        Assert.Equal(MinimapButtonsPart.Progression, form.MenuShown);
        Assert.Null(form.Picture!.Routes); Assert.NotNull(form.Picture.Progression);
        Click(form, form.Picture.Layout.Routes);
        Assert.Equal(MinimapButtonsPart.Routes, form.MenuShown);
        Assert.NotNull(form.Picture!.Routes); Assert.Null(form.Picture.Progression);
    });

    [Fact]
    public Task TheOpenSettingsFollowTheMapTabAndEqualMessagesDrawNothing() => RunOnSta(() =>
    {
        using var f = new Fixture();
        using var form = f.Form();
        form.Start(); Pump();
        Click(form, form.Picture!.Layout.Progression);
        var drawn = form.Drawn;
        for (var i = 0; i < 50; i++) { f.Report(); f.Settings.Update(s => s.OverlayX++); ProgressionMode.Choose(f.Settings, ProgressionMode.Targets[0]); form.WatchGame(); Pump(); }
        Assert.Equal(drawn, form.Drawn);
        ProgressionMode.Choose(f.Settings, ProgressionMode.Density); Pump(); // what the Map tab does
        Assert.Equal(drawn + 1, form.Drawn);
        Assert.True(form.Picture!.Progression!.Value.Has(ProgressionMode.Choices.Count - 1));
        ProgressionMode.Switch(f.Settings, true); Pump();
        Assert.Equal(drawn + 2, form.Drawn);
        Assert.True(form.Picture!.State.Progression);
        Click(form, form.Picture.Layout.Progression);
        drawn = form.Drawn;
        ProgressionMode.Choose(f.Settings, ProgressionMode.Density, on: false); Pump(); // the menu is closed
        Assert.Equal(drawn, form.Drawn);
    });

    [Theory]
    [InlineData(false, false, "Also turns on player tracking.")]
    [InlineData(true, false, "Waiting: player tracking is off.")]
    [InlineData(true, true, "")]
    public void TheButtonOfTheModeSaysWhenTheTrackingIsMissing(bool mode, bool tracking, string expected)
    {
        var state = new MinimapButtonsState(tracking ? MinimapTrackingState.Searching : MinimapTrackingState.Off, false, false, mode);
        Assert.Equal(expected, MinimapButtonsForm.TooltipText(MinimapButtonsPart.Switch, state, "en", false));
        Assert.Equal("Progression mode", MinimapButtonsForm.TooltipText(MinimapButtonsPart.Progression, state, "en", false));
        Assert.Equal("Progressionsmodus", MinimapButtonsForm.TooltipText(MinimapButtonsPart.Progression, state, "de", false));
    }

    [Fact]
    public Task TheButtonsGoWithTheMinimapAndAreNotDrawnWhileHidden() => RunOnSta(() =>
    {
        using var f = new Fixture();
        using var form = f.Form();
        form.Start(); Pump();
        foreach (var hide in new Action<bool>[] { form.SetSuppressed, form.SetForegroundSuppressed, form.SetPlacementHidden,
            hidden => f.Settings.Update(s => s.MinimapButtonsEnabled = !hidden), hidden => { f.Window = hidden ? null : Fixture.Screen; form.WatchGame(); } })
        {
            hide(true); Pump();
            Assert.False(form.Visible); Assert.False(f.Buttons.Window.Visible);
            var drawn = form.Drawn;
            f.Buttons.ToggleBossRush(); Pump();
            Assert.Equal(drawn, form.Drawn);
            hide(false); Pump();
            Assert.True(form.Visible); Assert.True(f.Buttons.Window.Visible);
            Assert.Equal(f.Settings.Current.BossRushEnabled, form.Picture!.State.BossRush);
        }
    });

    [Theory] // User report 2027-01-02: with player tracking the buttons stayed over menus until its next look, about two seconds.
    [InlineData(false)] [InlineData(true)]
    public Task AnOpenGameMenuHidesTheButtonsWithAndWithoutTracking(bool tracking) => RunOnSta(() =>
    {
        using var f = new Fixture();
        if (tracking) f.Buttons.ToggleTracking();
        Assert.Equal(tracking, f.Tracking.Running);
        bool? open = false;
        var gate = new object();
        using var form = f.Form((_, _) => { lock (gate) return open; });
        void Game(bool? value) { lock (gate) open = value; form.WatchGame(); }
        form.Start(); Pump();
        Assert.True(form.Visible);
        Click(form, form.Picture!.Layout.Routes);
        Game(true); // the tracking itself has not noticed anything yet
        Assert.True(WaitFor(() => !form.Visible));
        Assert.Equal((MinimapButtonsPart.None, true, false), (form.MenuShown, f.Buttons.GameMenuOpen, f.Tracking.FullWindowOpen));
        var drawn = form.Drawn;
        Game(null); // no picture is no proof that the menu is closed
        for (var i = 0; i < 20; i++) { f.Report(); form.WatchGame(); Pump(); Thread.Sleep(5); }
        Assert.False(form.Visible); Assert.Equal(drawn, form.Drawn);
        Game(false);
        Assert.True(WaitFor(() => form.Visible));
        Assert.Equal((drawn + 1, false), (form.Drawn, f.Buttons.GameMenuOpen));
        for (var i = 0; i < 20; i++) { form.WatchGame(); Pump(); Thread.Sleep(5); }
        Assert.Equal(drawn + 1, form.Drawn); // the same answer draws nothing
    });

    [Fact] // Stream picture 2027-01-02: Soulcrest did not know the UI size and the buttons stayed over the pet window for good.
    public Task WithoutTheUiSizeTheButtonsStillAskForMenus() => RunOnSta(() =>
    {
        using var f = new Fixture { Window = new(-12000, -12000, 2560, 1600) }; // 16:10, whose scaling is not proven
        Assert.Null(f.Hud.UiScaleFor(f.Window!.Value.Size));
        var open = false;
        using var form = f.Form((_, uiScale) => uiScale is null && Volatile.Read(ref open));
        form.Start(); Pump();
        Assert.True(form.Visible);
        Volatile.Write(ref open, true); form.WatchGame();
        Assert.True(WaitFor(() => !form.Visible));
    });

    [Fact]
    public Task HiddenButtonsDoNotAskForMenusAndReturningOnesAskAtOnce() => RunOnSta(() =>
    {
        using var f = new Fixture();
        var checks = 0;
        using var form = f.Form((_, _) => { Interlocked.Increment(ref checks); return false; });
        form.Start();
        Assert.True(WaitFor(() => Volatile.Read(ref checks) > 0));
        foreach (var hide in new Action<bool>[] { form.SetSuppressed, form.SetForegroundSuppressed, hidden => f.Settings.Update(s => s.MinimapButtonsEnabled = !hidden) })
        {
            hide(true); Pump(); Thread.Sleep(30);
            var before = Volatile.Read(ref checks);
            for (var i = 0; i < 5; i++) { form.WatchGame(); Pump(); }
            Assert.Equal(before, Volatile.Read(ref checks));
            hide(false);
            Assert.True(WaitFor(() => Volatile.Read(ref checks) > before));
        }
    });

    [Fact]
    public Task TheContextHidesTheButtonsOnlyWhereTheMinimapIsCovered() => RunOnSta(() =>
    {
        using var window = new Recorder();
        using var overlays = new OverlayWindows(OverlayWindow.Of("minimap-buttons", window));
        var settings = new AppSettings();
        bool Hidden(OverlayContext context) { overlays.ApplyContext(settings, context); return window.Suppressed; }
        Assert.False(Hidden(new(true, true, false, false, false)));
        Assert.False(Hidden(new(true, false, false, false, false))); // still searching: the switch must stay reachable
        Assert.False(Hidden(new(false, false, false, false, false)));
        Assert.True(Hidden(new(true, false, true, false, false)));
        Assert.True(Hidden(new(true, false, false, true, false)));
        Assert.True(Hidden(new(true, false, false, false, false) { FullWindowOpen = true }));
        Assert.True(Hidden(new(false, false, false, false, true, true)));
        Assert.True(Hidden(new(true, false, false, false, false) { VisualObservationSuspended = true }));
    });

    [RequiresFact(TestRequirement.MapData)]
    public void TheTrackingReportsAFullWindowOfTheGameOnce()
    {
        using var f = new Fixture();
        f.Settings.Current.LootTrackingEnabled = false; // the synthetic pictures take the offline visual path
        using var tracking = new MapTrackingService(f.Settings, new ProgressService(), f.Capture, hud: f.Hud);
        var changes = 0;
        using var menu = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "pet-window", "en-2026-10-03-uiscale-small.png"));
        using var play = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "map-tracking", "live-2026-10-03-screen.png"));
        void Look(Mat frame) => tracking.ProcessMiniMapFrame(new(0, 0, 200, 200), new(0, 0, frame.Width, frame.Height), frame, CancellationToken.None);
        tracking.Changed += () => changes += tracking.FullWindowOpen ? 1 : 0;
        Look(menu);
        Assert.True(tracking.FullWindowOpen); Assert.True(changes > 0);
        Look(play);
        Assert.False(tracking.FullWindowOpen);
        Look(menu);
        tracking.Shutdown();
        Assert.False(tracking.FullWindowOpen);
    }

    [Fact]
    public void DiagnosisNamesTheStatesAndNoRoute()
    {
        using var f = new Fixture();
        var contributor = DiagnosticContributors.Create(new Provider(f.Buttons, f.Settings, f.Hud, f.Tracking, f.Targets)).Single(item => item.FeatureIds.Contains("minimap-buttons"));
        Assert.Equal(DiagnosticStatus.Waiting, contributor.Collect("minimap-buttons").Status);
        f.Buttons.Window = (true, false, true);
        var result = contributor.Collect("minimap-buttons");
        Assert.Equal(DiagnosticStatus.Healthy, result.Status);
        Assert.Equal((true, 2, false), (result.Facts["visible"], result.Facts["ownRoutes"], result.Facts["bossRush"]));
        Assert.Equal(false, result.Facts["gameMenuOpen"]);
        Assert.Equal((false, true, false), (result.Facts["routeMenuOpen"], result.Facts["progressionMenuOpen"], result.Facts["progression"]));
        Assert.Equal((1, 4, "5", false, false), (result.Facts["progressionTargets"], result.Facts["progressionGenera"], result.Facts["progressionGoal"],
            result.Facts["progressionHighestDensity"], result.Facts["progressionTargetKnown"]));
        f.Targets.SetProgression(new("progression", "altgard", 1, 2, "Private pet name", "Pet", null, PetId: "pet"));
        result = contributor.Collect("minimap-buttons");
        Assert.Equal(true, result.Facts["progressionTargetKnown"]);
        Assert.DoesNotContain("Private", System.Text.Json.JsonSerializer.Serialize(result));
        Assert.DoesNotContain("Ore", System.Text.Json.JsonSerializer.Serialize(result));
        Assert.False(f.Tracking.Running); // looking starts nothing
        f.Settings.Update(s => s.MinimapButtonsEnabled = false);
        Assert.Equal(DiagnosticStatus.Disabled, contributor.Collect("minimap-buttons").Status);
    }

    private static nint At(RectangleF area) => ((int)(area.Y + area.Height / 2) << 16) | (int)(area.X + area.Width / 2);
    private static void Click(Form form, RectangleF area)
    {
        SendMessage(form.Handle, 0x0200, 0, At(area)); SendMessage(form.Handle, 0x0201, 1, At(area)); SendMessage(form.Handle, 0x0202, 0, At(area));
        Pump();
    }
    private static void RightClick(Form form, RectangleF area)
    {
        SendMessage(form.Handle, 0x0200, 0, At(area)); SendMessage(form.Handle, 0x0204, 2, At(area)); SendMessage(form.Handle, 0x0205, 0, At(area));
        Pump();
    }
    private static RectangleF InMenu(MinimapButtonsForm form, RectangleF place)
    {
        var layout = form.Picture!.Layout;
        return new(layout.Menu.X + place.X * layout.Scale, layout.Menu.Y + place.Y * layout.Scale, place.Width * layout.Scale, place.Height * layout.Scale);
    }
    private static void Pump() { for (var i = 0; i < 3; i++) Application.DoEvents(); }
    private static bool WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++) { Pump(); Thread.Sleep(10); }
        return done();
    }

    private static Task RunOnSta(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); completion.SetResult(); }
            catch (Exception error) { completion.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); return completion.Task;
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    private sealed class Recorder : Form, IContextOverlayWindow
    {
        public bool Suppressed { get; private set; }
        public void SetSuppressed(bool suppressed) => Suppressed = suppressed;
        public void SetPlacementHidden(bool hidden) { }
        public void SetForegroundSuppressed(bool suppressed) { }
    }

    private sealed class Provider(params object[] services) : IServiceProvider
    {
        public object? GetService(Type type) => services.FirstOrDefault(type.IsInstanceOfType);
    }

    private sealed class FakeSource : INetworkLootSource
    {
        public int Starts { get; private set; }
        public bool Running { get; private set; }
        public string Status => "test";
        public bool StatusIsError => false;
        public string? Connection => null;
        public long Packets => 0;
        public long Messages => 0;
        public IReadOnlyList<int> UnknownPets => [];
        public event Action? Changed;
        public event Action<NetworkSoul>? SoulGained { add { } remove { } }
        public void Start() { Starts++; Running = true; Changed?.Invoke(); }
        public void Stop() { Running = false; Changed?.Invoke(); }
    }

    private sealed class Fixture : IDisposable
    {
        // Far outside every monitor, so the test windows never appear over the user's game.
        public static readonly Rectangle Screen = new(-12000, -12000, 2560, 1440);
        private readonly string _folder = Directory.CreateTempSubdirectory("soulcrest-minimap-").FullName;
        private readonly (string Path, byte[]? Content)[] _files = new[] { AppPaths.SettingsFile, AppPaths.TargetsFile, AppPaths.RoutesFile, AppPaths.LegacyRoutesFile }
            .Select(path => (path, File.Exists(path) ? File.ReadAllBytes(path) : null)).ToArray();
        public Rectangle? Window { get; set; } = Screen;
        public SettingsService Settings { get; } = new();
        public GameCaptureService Capture { get; } = new();
        public FakeSource Source { get; } = new();
        public GameHudService Hud { get; }
        public MapTrackingService Tracking { get; }
        public MapTargetsService Targets { get; }
        public MinimapButtonsService Buttons { get; }

        public Fixture()
        {
            foreach (var (path, _) in _files) File.Delete(path);
            RouteStop[] stops = [new("altgard", 100, 100, "A", "resource", null), new("altgard", 200, 200, "B", "resource", null)];
            RouteFile.Save(AppPaths.RoutesFile, new SavedRoute[] { new("ore", "Ore loop", stops, Color: "#facc15"),
                new("episode", "Episode 1", stops, Category: LevelingRouteStyle.Category), new("herbs", "Herb run", stops, Color: "#4ade80") });
            (Settings.Current.ProgressionEnabled, Settings.Current.ProgressionKinds, Settings.Current.ProgressionGoal) = (false, ["pets"], 5);
            (Settings.Current.MapTrackingActive, Settings.Current.BossRushEnabled, Settings.Current.MinimapButtonsEnabled, Settings.Current.MapRegion) = (false, false, true, null);
            Hud = new(Settings, new ExplorationService(Path.Combine(_folder, "exploration.json"), []), () => GameHudFile.Settings(-2, (11, GameHudFile.Character(GameHudFile.Hud()))), () => Window);
            Hud.Mark(new(Screen.X + 2144, Screen.Y + 88, 416, 457));
            Tracking = new(Settings, new ProgressService(), Capture, hud: Hud)
            { TrackingPrerequisitesForTests = () => true, TrackingLoopForTests = token => Task.Delay(Timeout.Infinite, token) };
            Targets = new();
            Buttons = new(Tracking, Targets, new TrackerService(Settings, Source), Settings);
        }

        public MinimapButtonsForm Form(Func<Rectangle, double?, bool?>? menuOpen = null) => new(Buttons, Settings, Hud, null, () => Window, menuOpen);

        /// <summary>One message of the running tracking without a change the buttons show.</summary>
        public void Report() => Tracking.SetAnchor(.5, .5);

        public void Dispose()
        {
            Tracking.Shutdown();
            Buttons.Dispose(); Tracking.Dispose(); Hud.Dispose(); Capture.Dispose();
            foreach (var (path, content) in _files)
                if (content is null) File.Delete(path); else File.WriteAllBytes(path, content);
            Directory.Delete(_folder, recursive: true);
        }
    }
}
