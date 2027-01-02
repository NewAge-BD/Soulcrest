using System.Buffers.Binary;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Soulcrest.App.Capture;
using Soulcrest.App.Components;
using Soulcrest.App.Services;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>Synthetic settings files in the game's layout; no real character or mask value.</summary>
internal static class GameHudFile
{
    internal static byte[] Write(int? step, params (long Id, string Json)[] characters)
    {
        using var stream = new MemoryStream();
        void Number(int value) { Span<byte> four = stackalloc byte[4]; BinaryPrimitives.WriteInt32LittleEndian(four, value); stream.Write(four); }
        void Block(string json) { var bytes = Encoding.UTF8.GetBytes(json + "\0"); Number(bytes.Length); stream.Write(bytes); }
        Block("{\r\n\t\"Version\": 103" + (step is { } value ? ",\r\n\t\"UIScale_PC\": " + value : "") + "\r\n}");
        Number(0);
        Number(characters.Length);
        Span<byte> eight = stackalloc byte[8];
        foreach (var (id, json) in characters) { BinaryPrimitives.WriteInt64LittleEndian(eight, id); stream.Write(eight); Block(json); }
        var data = stream.ToArray();
        byte[] mask = [0x11, 0x5C, 0xE3, 0x07];
        for (var i = 0; i < data.Length; i++) data[i] ^= mask[i % 4];
        return data;
    }

    internal static string Hud(double x = 0, double y = 76.25, double width = 555, double height = 650, int horizontal = 3, int vertical = 1,
        bool hide = false, int sizeStep = 0) => FormattableString.Invariant(
        $$"""{"Tag":"Minimap","HA":{{horizontal}},"VA":{{vertical}},"HO":{{x}},"VO":{{y}},"Size":[{{width}},{{height}}],"Hide":{{(hide ? "true" : "false")}},"SizeStep":{{sizeStep}}}""");

    internal static string Character(string minimap, int? index = null, string? second = null) =>
        "{\"Version\":102," + (index is { } i ? "\"HudEditPresetIndex\":" + i + "," : "") + "\"HudEditPreset\":[{\"Name\":\"\",\"Edit\":{\"Minimap\":" + minimap
        + "}},{\"Name\":\"\",\"Edit\":{" + (second is null ? "" : "\"Minimap\":" + second) + "}}]}";

    internal static GameHudSettings Settings(int? step, params (long Id, string Json)[] characters) => GameHudSettings.Parse(Write(step, characters))!;
}

public sealed class GameHudSettingsTests
{
    private static readonly Rectangle Window = new(0, 0, 2560, 1440);

    [Theory] // All five steps match the factors measured on pictures (docs/UI_SCALE.md).
    [InlineData(-2, .9375, 2144, 88, 2560, 545)] [InlineData(-1, 1, 2116, 94, 2560, 581)] [InlineData(0, 1.0625, 2088, 100, 2560, 617)]
    [InlineData(1, 1.125, 2060, 106, 2560, 654)] [InlineData(2, 1.25, 2005, 118, 2560, 726)]
    public void EveryUiSizePlacesTheMapBelowItsTitleRow(int step, double scale, int left, int top, int right, int bottom)
    {
        var game = GameHudFile.Settings(step, (11, GameHudFile.Character(GameHudFile.Hud())));
        Assert.Equal(scale, game.UiScale!.Value, 6);
        var area = game.MinimapArea(11, Window)!.Value;
        Assert.InRange(area.Left, left - 1, left + 1); Assert.InRange(area.Top, top - 1, top + 1);
        Assert.InRange(area.Right, right - 1, right + 1); Assert.InRange(area.Bottom, bottom - 1, bottom + 1);
    }

    [Theory]
    [InlineData(0, 0, 3440, 1440)] [InlineData(0, 0, 3840, 2160)] [InlineData(0, 0, 1920, 1080)] [InlineData(2560, -200, 5120, 1440)]
    public void TheMapFollowsItsAnchorInWideAndOffsetWindows(int x, int y, int width, int height)
    {
        var window = new Rectangle(x, y, width, height);
        var game = GameHudFile.Settings(-2, (11, GameHudFile.Character(GameHudFile.Hud())), (12, GameHudFile.Character(GameHudFile.Hud(x: 20, horizontal: 1, vertical: 3, y: -10))),
            (13, GameHudFile.Character(GameHudFile.Hud(x: 0, y: 0, horizontal: 2, vertical: 2))));
        var scale = .75 * height / 1440;
        var right = game.MinimapArea(11, window)!.Value;
        Assert.Equal(window.Right, right.Right); Assert.InRange(right.Width, 555 * scale - 1, 555 * scale + 1);
        var left = game.MinimapArea(12, window)!.Value;
        Assert.InRange(left.Left, x + 20 * scale - 1, x + 20 * scale + 1); Assert.InRange(left.Bottom, window.Bottom - 10 * scale - 1, window.Bottom - 10 * scale + 1);
        var centre = game.MinimapArea(13, window)!.Value;
        Assert.InRange(centre.Left + centre.Width / 2d, x + width / 2d - 1, x + width / 2d + 1);
    }

    [Theory] // Unproven window shapes never get a guessed area: 16:10, a title bar, small and very tall windows.
    [InlineData(2560, 1600)] [InlineData(1920, 1111)] [InlineData(1280, 720)] [InlineData(5120, 2880)] [InlineData(0, 0)]
    public void UnprovenWindowsHaveNoArea(int width, int height) => Assert.Null(
        GameHudFile.Settings(-2, (11, GameHudFile.Character(GameHudFile.Hud()))).MinimapArea(11, new(0, 0, width, height)));

    [Fact]
    public void TheSelectedPresetCountsAndUnknownFormsAreLeftOut()
    {
        var other = GameHudFile.Hud(x: -11.75, y: 98.75, height: 572);
        var game = GameHudFile.Settings(-2, (1, GameHudFile.Character(GameHudFile.Hud(), 1, other)), (2, GameHudFile.Character(GameHudFile.Hud(), 1)),
            (3, GameHudFile.Character(GameHudFile.Hud(), 9)), (4, GameHudFile.Character(GameHudFile.Hud(sizeStep: 1))), (5, "{\"Version\":102}"),
            (6, GameHudFile.Character(GameHudFile.Hud(width: 0))), (7, "not json"), (8, GameHudFile.Character(GameHudFile.Hud(hide: true))), (9, GameHudFile.Character(GameHudFile.Hud(horizontal: 0))));
        Assert.Equal(-11.75, game.Minimaps[1].OffsetX);
        Assert.Equal(new long[] { 1, 2, 5, 8, 9 }, game.Minimaps.Keys.Order());
        Assert.Equal((GameHudSettings.DefaultMinimap, GameHudSettings.DefaultMinimap), (game.Minimaps[2], game.Minimaps[5])); // never edited
        Assert.False(game.ListsEveryCharacter);
        Assert.True(game.Minimaps[8].Hidden);
        Assert.Null(game.MinimapArea(9, Window));
        Assert.Null(game.MinimapArea(99, Window));
    }

    [Fact]
    public void ForeignDamagedAndCutFilesAreRejectedWithoutAnException()
    {
        var file = GameHudFile.Write(-2, (11, GameHudFile.Character(GameHudFile.Hud())), (12, GameHudFile.Character(GameHudFile.Hud())));
        Assert.Null(GameHudSettings.Parse([]));
        Assert.Null(GameHudSettings.Parse(new byte[64]));
        Assert.Null(GameHudSettings.Parse(Encoding.UTF8.GetBytes("[/Script/Engine.GameUserSettings]\r\nResolutionSizeX=2560\r\n")));
        for (var length = 0; length < file.Length; length++) GameHudSettings.Parse(file.AsSpan(0, length));
        Assert.Single(GameHudSettings.Parse(file.AsSpan(0, file.Length - 3))!.Minimaps);
        var random = new Random(4711);
        for (var round = 0; round < 500; round++)
        {
            var damaged = file.ToArray();
            for (var hit = 0; hit < 4; hit++) damaged[random.Next(damaged.Length)] ^= (byte)random.Next(1, 256);
            GameHudSettings.Parse(damaged);
        }
        Assert.Null(GameHudFile.Settings(null).UiScale);
        Assert.Null(GameHudFile.Settings(3).UiScale);
        Assert.Null(GameHudSettings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.dat")));
    }

    [Fact]
    public void LoadingLeavesTheFileUntouchedAndUnlocked()
    {
        var path = Path.Combine(Path.GetTempPath(), "soulcrest-hud-" + Guid.NewGuid().ToString("N") + ".dat");
        try
        {
            var bytes = GameHudFile.Write(0, (11, GameHudFile.Character(GameHudFile.Hud())));
            File.WriteAllBytes(path, bytes);
            var written = File.GetLastWriteTimeUtc(path);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) Assert.NotNull(GameHudSettings.Load(path)); // the game still holds it
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Equal(written, File.GetLastWriteTimeUtc(path));
        }
        finally { File.Delete(path); }
    }

    [Fact] // User report 2027-01-02: on another computer the file was not found in the two folders known until then.
    public void EverySaveFolderIsSearchedAndTheClientPlayedLastCounts()
    {
        Assert.EndsWith(Path.DirectorySeparatorChar + "AION2", GameHudSettings.SearchFolder);
        using var folder = new SaveFolders();
        Assert.Equal(new(null, GameHudFileState.Missing), GameHudSettings.Read(null, folder.Root));
        Assert.Equal(GameHudFileState.Missing, GameHudSettings.Read(null, Path.Combine(folder.Root, "missing")).State);
        folder.Write("Saved", GameHudFile.Write(2), hours: 0);
        folder.Write("Backup", GameHudFile.Write(0), hours: 9); // not a save folder of the game
        Assert.Equal((2, GameHudFileState.Read), (GameHudSettings.Read(null, folder.Root).Game!.UiSizeStep, GameHudSettings.Read(null, folder.Root).State));
        foreach (var (name, step, hours) in new[] { ("Saved_Steam", -1, 1), ("Saved_Global", 1, 2), ("Saved_Other", -2, 3) })
        {
            folder.Write(name, GameHudFile.Write(step), hours);
            Assert.Equal(step, GameHudSettings.Read(null, folder.Root).Game!.UiSizeStep);
        }
        folder.Write("Saved_Other", new byte[64], hours: 4); // another format: the other client still serves
        Assert.Equal(1, GameHudSettings.Read(null, folder.Root).Game!.UiSizeStep);
    }

    [Fact]
    public void AMissingAndAnUnreadableFileAreToldApart()
    {
        using var folder = new SaveFolders();
        folder.Write("Saved_Steam", new byte[64], hours: 0);
        Assert.Equal(new(null, GameHudFileState.Unreadable), GameHudSettings.Read(null, folder.Root));
    }

    [Fact]
    public void TheChosenFileWinsWhileItExistsAndOtherFilesAreNeverOpened()
    {
        using var folder = new SaveFolders();
        folder.Write("Saved_Steam", GameHudFile.Write(-1), hours: 5);
        var chosen = folder.Write("Elsewhere", GameHudFile.Write(2), hours: 0);
        Assert.Equal(2, GameHudSettings.Read(chosen, folder.Root).Game!.UiSizeStep);
        var other = Path.Combine(folder.Root, "Game.ini");
        File.Copy(chosen, other);
        Assert.Equal(-1, GameHudSettings.Read(other, folder.Root).Game!.UiSizeStep); // the name decides, not the content
        File.Delete(chosen);
        Assert.Equal(-1, GameHudSettings.Read(chosen, folder.Root).Game!.UiSizeStep);
    }

    [Fact]
    public void AHudThatWasNeverEditedUsesTheGamesOwnPlace()
    {
        // Measured edges of the map on the user picture live-2026-10-03-screen.png (2560×1440, UI size "Small").
        var expected = Rectangle.FromLTRB(2220, 125, 2534, 334);
        var game = GameHudFile.Settings(-1, (11, GameHudFile.Character(GameHudFile.Hud())), (12, "{\"Version\":102}"));
        Assert.Equal(expected, game.MinimapArea(12, Window));
        Assert.Equal(expected, game.DefaultMinimapArea(99, Window)); // not listed at all
        Assert.Null(game.DefaultMinimapArea(11, Window));
        Assert.Null(game.DefaultMinimapArea(99, new(0, 0, 2560, 1600)));
        Assert.Null(GameHudFile.Settings(null, (11, GameHudFile.Character(GameHudFile.Hud()))).DefaultMinimapArea(99, Window)); // UI size unknown: no guess
        // A file that was not understood completely leaves open whether the character has its own layout.
        Assert.Null(GameHudFile.Settings(-1, (11, "not json")).DefaultMinimapArea(99, Window));
        var cut = GameHudFile.Write(-1, (11, GameHudFile.Character(GameHudFile.Hud())), (12, GameHudFile.Character(GameHudFile.Hud())));
        Assert.Null(GameHudSettings.Parse(cut.AsSpan(0, cut.Length - 3))!.DefaultMinimapArea(99, Window));
    }

    private sealed class SaveFolders : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("soulcrest-hud-").FullName;

        public string Write(string name, byte[] data, int hours)
        {
            var folder = Directory.CreateDirectory(Path.Combine(Root, name, "PersistentDownloadDir", "UserSetting")).FullName;
            var path = Path.Combine(folder, GameHudSettings.FileName);
            File.WriteAllBytes(path, data);
            File.SetLastWriteTimeUtc(path, new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(hours));
            return path;
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}

[Collection("Settings file")]
public sealed class GameHudServiceTests
{
    [Fact]
    public void EachCharacterGetsItsOwnPlaceWithoutReadingTheFileAgain()
    {
        using var f = new Fixture();
        f.Bind(11, 1);
        var first = f.Hud.Minimap;
        f.Bind(12, 2);
        var second = f.Hud.Minimap;
        Assert.Equal((MinimapSource.Game, MinimapSource.Game), (first.Source, second.Source));
        Assert.NotEqual(first.Area, second.Area);
        f.Bind(11, 3);
        Assert.Equal(first, f.Hud.Minimap);
        Assert.Equal(1, f.Reads);
        Assert.Equal(.9375, f.Hud.UiScaleFor(new(2560, 1440)));
        Assert.Null(f.Hud.UiScaleFor(new(1920, 1200))); // unproven window: the recognitions search as before
        // A loading screen or a look at another profile keeps the minimap of the character in play.
        f.Exploration.MarkNetworkStale();
        f.Exploration.Select(f.Exploration.Characters.First(c => c.Name == "Synthetic 12").Id);
        Assert.Equal(first, f.Hud.Minimap);
    }

    [Fact]
    public void RepeatedProgressMessagesCauseNoWorkAndNoEvent()
    {
        using var f = new Fixture();
        f.Bind(11, 1);
        var (changes, windows) = (f.Changes, f.Windows);
        for (var i = 0; i < 200; i++) f.Exploration.ApplyNetworkTeleports(new(new HashSet<int> { 1 }), new(new(11, 7, 1, "Synthetic 11"), 1, 10 + i, DateTimeOffset.UnixEpoch));
        for (var i = 0; i < 50; i++) f.Settings.Update(s => s.FollowPlayer = !s.FollowPlayer);
        Assert.Equal((changes, windows, 1), (f.Changes, f.Windows, f.Reads));
        for (var i = 0; i < 50; i++) f.Hud.UpdateWindow();
        Assert.Equal((changes, 1), (f.Changes, f.Reads));
        f.Window = new(0, 0, 3840, 2160);
        f.Hud.UpdateWindow();
        Assert.Equal((changes + 1, 1), (f.Changes, f.Reads));
        Assert.Equal(3840, f.Hud.Minimap.Area!.Value.Right);
    }

    [Fact]
    public void AGameStartedLaterSuppliesTheAreaWithoutAnotherCharacterOrTheButtons()
    {
        using var f = new Fixture();
        f.Window = null;
        f.Bind(11, 1);
        Assert.Null(f.Hud.Minimap.Area);
        f.Window = new(0, 0, 2560, 1440);
        f.Bind(11, 2); // the same character enters the world
        Assert.Equal(MinimapSource.Game, f.Hud.Minimap.Source);

        using var other = new Fixture();
        other.Window = null;
        other.Bind(11, 1);
        other.Settings.Current.MapTrackingActive = false;
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(other.Settings, new ProgressService(), capture, hud: other.Hud);
        var ready = false;
        tracking.TrackingPrerequisitesForTests = () => ready;
        tracking.TrackingLoopForTests = token => Task.Delay(Timeout.Infinite, token);
        Assert.Null(tracking.Region);
        other.Window = new(0, 0, 2560, 1440);
        ready = true;
        tracking.Start();
        Assert.Equal(other.Hud.Minimap.Area, tracking.Region);
        Assert.NotNull(tracking.Region);
        Assert.True(tracking.Running);
        tracking.Stop();
    }

    [Fact]
    public void AnUnknownWindowCausesNoWorkOnRepeatedProgressMessages()
    {
        using var f = new Fixture();
        f.Window = new(0, 0, 1920, 1200);
        f.Bind(11, 1);
        var (changes, reads) = (f.Changes, f.Reads);
        for (var i = 0; i < 200; i++) f.Exploration.ApplyNetworkTeleports(new(new HashSet<int> { 1 }), new(new(11, 7, 1, "Synthetic 11"), 1, 10 + i, DateTimeOffset.UnixEpoch));
        Assert.Equal((changes, reads), (f.Changes, f.Reads));
        Assert.Null(f.Hud.Minimap.Area);
    }

    [Fact]
    public void AWideWindowWithATitleBarIsNotAKnownOne()
    {
        using var f = new Fixture();
        f.Window = new(200, 100, 3442, 1471); // 3440×1440 and a title bar
        f.TitleBar = true;
        f.Bind(11, 1);
        Assert.Null(f.Hud.Minimap.Area);
        Assert.Null(f.Hud.UiScaleFor(f.Window.Value.Size));
        Assert.False(f.Hud.UseGamePlace());
        (f.Window, f.TitleBar) = (new(200, 100, 3440, 1440), false);
        f.Hud.UpdateWindow();
        Assert.Equal(MinimapSource.Game, f.Hud.Minimap.Source);
        Assert.Equal(.9375, f.Hud.UiScaleFor(f.Window.Value.Size));
    }

    [Theory]
    [InlineData(System.Windows.Forms.FormBorderStyle.None, false)]
    [InlineData(System.Windows.Forms.FormBorderStyle.Sizable, true)]
    public void WindowsReportsTheTitleBarOfARealWindow(System.Windows.Forms.FormBorderStyle border, bool expected)
    {
        using var form = new System.Windows.Forms.Form { FormBorderStyle = border, StartPosition = System.Windows.Forms.FormStartPosition.Manual,
            Bounds = new(50, 50, 640, 400), ShowInTaskbar = false, Opacity = 0 };
        Assert.Equal(expected, MonitorCapture.HasTitleBar(form.Handle));
        Assert.False(MonitorCapture.HasTitleBar(0));
    }

    [Fact]
    public void RefreshTakesOverChangesAndAFailedReadKeepsTheOldValues()
    {
        using var f = new Fixture();
        f.Bind(11, 1);
        var before = f.Hud.Minimap;
        f.File = null;
        Assert.False(f.Hud.Refresh());
        Assert.Equal((before, -2), (f.Hud.Minimap, f.Hud.UiSizeStep));
        f.File = GameHudFile.Settings(2, (11, GameHudFile.Character(GameHudFile.Hud(y: 200))));
        Assert.True(f.Hud.Refresh());
        Assert.Equal((2, 1.25, 3), (f.Hud.UiSizeStep, f.Hud.UiScale, f.Reads));
        Assert.True(f.Hud.Minimap.Area!.Value.Top > before.Area!.Value.Top);
    }

    [Fact]
    public void AMarkedAreaBelongsToOneCharacterAndWinsUntilTheGamePlaceIsChosenAgain()
    {
        using var f = new Fixture();
        f.Bind(11, 1);
        var game = f.Hud.Minimap;
        var marked = new Rectangle(1700, 300, 400, 380);
        f.Hud.Mark(marked);
        f.Hud.SetAnchor(.4, .6);
        Assert.Equal(new MinimapPlace(marked, .4, .6, MinimapSource.Manual), f.Hud.Minimap);
        Assert.True(f.Hud.Refresh());
        Assert.Equal(marked, f.Hud.Minimap.Area);
        f.Bind(12, 2);
        Assert.Equal(MinimapSource.Game, f.Hud.Minimap.Source);
        f.Bind(11, 3);
        Assert.Equal(new MinimapPlace(marked, .4, .6, MinimapSource.Manual), f.Hud.Minimap);
        using (var restarted = f.Restart(window: null)) Assert.Equal(marked, restarted.Minimap.Area);
        Assert.Null(f.Settings.Current.MapRegion);
        Assert.True(f.Hud.UseGamePlace());
        Assert.Equal(game, f.Hud.Minimap);
    }

    [Fact]
    public void WithoutGameWindowOrFileTheSavedPlaceOfTheCharacterStays()
    {
        using var f = new Fixture();
        f.Bind(11, 1);
        var place = f.Hud.Minimap;
        f.File = null;
        using var restarted = f.Restart(window: null);
        Assert.Equal(place with { Source = MinimapSource.Saved }, restarted.Minimap);
        Assert.Null(restarted.UiScale);
        Assert.False(restarted.UseGamePlace());
    }

    [Fact]
    public void WithoutTheGameFileOneMarkedAreaStillServesEveryCharacter()
    {
        using var f = new Fixture(file: false);
        f.Bind(11, 1);
        var marked = new Rectangle(1700, 300, 400, 380);
        f.Hud.Mark(marked);
        f.Bind(12, 2);
        Assert.Equal((MinimapSource.Shared, marked), (f.Hud.Minimap.Source, f.Hud.Minimap.Area));
    }

    [Fact]
    public void AnOlderSharedAreaServesUnknownCharactersAndAMarkedSeeThroughMapIsKept()
    {
        var old = new Rectangle(2147, 85, 409, 460);
        using (var f = new Fixture(old))
        {
            Assert.Equal((MinimapSource.Shared, old), (f.Hud.Minimap.Source, f.Hud.Minimap.Area));
            f.Bind(99, 1); // not in the game's file
            Assert.Equal((MinimapSource.Shared, old), (f.Hud.Minimap.Source, f.Hud.Minimap.Area));
            f.Bind(11, 2); // overlaps the minimap: the exact place of the character replaces it
            Assert.Equal(MinimapSource.Game, f.Hud.Minimap.Source);
        }
        var seeThrough = new Rectangle(1792, 960, 518, 469);
        using var other = new Fixture(seeThrough);
        other.Bind(11, 1);
        Assert.Equal((MinimapSource.Shared, seeThrough), (other.Hud.Minimap.Source, other.Hud.Minimap.Area));
        Assert.True(other.Hud.UseGamePlace());
        Assert.Equal(MinimapSource.Game, other.Hud.Minimap.Source);
    }

    [Fact] // User report 2027-01-02: the second character got the minimap place of the first.
    public void ACharacterTheFileDoesNotListGetsTheGamesPlaceWithoutKeepingIt()
    {
        using var f = new Fixture();
        f.Bind(11, 1);
        var first = f.Hud.Minimap;
        f.Bind(99, 2);
        Assert.Equal(MinimapSource.Default, f.Hud.Minimap.Source);
        Assert.NotEqual(first.Area, f.Hud.Minimap.Area);
        Assert.Null(f.Exploration.CurrentMinimapOwner().Minimap);
        Assert.False(f.Hud.GameKnowsCharacter);
        f.File = GameHudFile.Settings(-2, (99, GameHudFile.Character(GameHudFile.Hud(y: 200))));
        Assert.True(f.Hud.Refresh());
        Assert.Equal(MinimapSource.Game, f.Hud.Minimap.Source);
        var marked = new Rectangle(1700, 300, 400, 380);
        f.Bind(98, 3);
        Assert.Equal(MinimapSource.Default, f.Hud.Minimap.Source);
        f.Hud.Mark(marked);
        Assert.Equal(new MinimapPlace(marked, .5, .5, MinimapSource.Manual), f.Hud.Minimap);
    }

    [Fact]
    public void AChosenFileIsKeptOnlyWhenItHasTheRightNameAndCanBeRead()
    {
        using var f = new Fixture(file: false);
        f.Settings.Current.GameSettingsFile = null;
        var (good, bad) = (Path.Combine("X", GameHudSettings.FileName), Path.Combine("Y", GameHudSettings.FileName));
        var asked = new List<string?>();
        using var hud = new GameHudService(f.Settings, f.Exploration, path =>
        {
            asked.Add(path);
            return path == good ? new(GameHudFile.Settings(1), GameHudFileState.Read) : new(null, path == bad ? GameHudFileState.Unreadable : GameHudFileState.Missing);
        }, () => null);
        var changes = 0;
        hud.Changed += () => changes++;
        Assert.Equal(GameHudFileState.Missing, hud.FileState);
        Assert.Equal(GameHudFileState.WrongFile, hud.ChooseFile(Path.Combine("X", "Game.ini")));
        Assert.Equal([null], asked); // another file is not even opened
        Assert.Equal(GameHudFileState.Unreadable, hud.ChooseFile(bad));
        Assert.Equal((null, GameHudFileState.Missing, 0), (hud.ChosenFile, hud.FileState, changes));
        Assert.Equal(GameHudFileState.Read, hud.ChooseFile(good));
        Assert.Equal((good, GameHudFileState.Read, 1, 1), (hud.ChosenFile, hud.FileState, hud.UiSizeStep, changes));
        Assert.Equal(good, new SettingsService().Current.GameSettingsFile); // survives a restart
        Assert.True(hud.Refresh());
        Assert.Equal(good, asked[^1]);
        Assert.False(hud.SearchFile());
        Assert.Equal((null, GameHudFileState.Missing, 1), (hud.ChosenFile, hud.FileState, hud.UiSizeStep)); // the values read so far stay
        Assert.Null(asked[^1]);
    }

    [Theory]
    [InlineData("en", "Choose file …", "How to find the file", "did not find", "named exactly", "Search automatically again")]
    [InlineData("de", "Datei angeben …", "So findest du die Datei", "nicht gefunden", "Sie muss genau", "Wieder automatisch suchen")]
    public async Task TheOptionsExplainAMissingFileAndTakeTheChosenOne(string language, string button, string guide, string missing, string wrong, string search)
    {
        var previous = UiText.Language;
        using var f = new Fixture(file: false);
        var good = Path.Combine(GameHudSettings.SearchFolder, "Saved_Example", GameHudSettings.FileName);
        using var hud = new GameHudService(f.Settings, f.Exploration,
            path => path == good ? new(GameHudFile.Settings(0), GameHudFileState.Read) : new(null, GameHudFileState.Missing), () => null);
        f.Settings.Current.UiLanguage = language; // saving a setting applies it
        string? picked = null;
        try
        {
            UiText.Language = language;
            await using var services = new ServiceCollection().BuildServiceProvider();
            await using var renderer = new ViewRenderer(services, NullLoggerFactory.Instance);
            var view = await renderer.RenderAsync<GameSettingsRefresh>(("Hud", hud), ("Picker", (Func<Task<string?>>)(() => Task.FromResult(picked))));
            var html = await view.Html();
            Preview("missing", await view.Markup());
            foreach (var text in new[] { button, guide, missing, GameHudSettings.FileName, "Saved_Steam", "Saved_Global", "PersistentDownloadDir", "UserSetting" }) Assert.Contains(text, html);
            Assert.DoesNotContain(wrong, await view.Click("button", button)); // cancelled
            picked = Path.Combine("X", "Game.ini");
            html = await view.Click("button", button);
            Assert.Contains(wrong, html);
            Assert.Contains(guide, html);
            picked = good;
            html = await view.Click("button", button);
            Preview("chosen", await view.Markup());
            Assert.DoesNotContain(guide, html);
            Assert.DoesNotContain("status error", html);
            Assert.Contains(search, html);
            Assert.Contains(@"%LOCALAPPDATA%\AION2\Saved_Example", html);
            Assert.DoesNotContain(Environment.UserName + Path.DirectorySeparatorChar, html);
            Assert.Contains(guide, await view.Click("button", search));
        }
        finally { UiText.Language = previous; }

        void Preview(string state, string markup)
        {
            if (Environment.GetEnvironmentVariable("SOULCREST_GAME_SETTINGS_PREVIEW") is { Length: > 0 } output)
                File.WriteAllText(Path.Combine(output, $"{language}-{state}.html"), markup);
        }
    }

    [Fact]
    public async Task TrackingUsesTheAreaOfTheCharacterAndStartsOnceTheGameSuppliesIt()
    {
        using var f = new Fixture();
        f.Settings.Current.MapTrackingActive = true;
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(f.Settings, new ProgressService(), capture, hud: f.Hud);
        var started = 0;
        tracking.TrackingPrerequisitesForTests = () => true;
        tracking.TrackingLoopForTests = async token => { Interlocked.Increment(ref started); await Task.Delay(Timeout.Infinite, token); };
        Assert.Null(tracking.Region);
        Assert.False(tracking.Running);
        Assert.Equal("Kartenbereich markieren, dann Tracking starten.", tracking.Status);
        f.Bind(11, 1);
        Assert.Equal(f.Hud.Minimap.Area, tracking.Region);
        Assert.True(tracking.Running);
        for (var i = 0; i < 1000 && Volatile.Read(ref started) == 0; i++) await Task.Delay(10); // stopping earlier could cancel the loop before it began
        var generation = tracking.ContextGeneration;
        var area = tracking.Region;
        f.Bind(12, 2);
        Assert.NotEqual(area, tracking.Region);
        Assert.True(tracking.ContextGeneration > generation); // results of the old area are void
        tracking.Stop();
        f.Bind(11, 3);
        Assert.False(tracking.Running); // switched off stays off
        Assert.StartsWith("Kartenbereich: ", tracking.Status); // and never asks for an area that is already known
        Assert.Equal(1, started);
    }

    [Fact]
    public void DiagnosisNamesSourceAndSizeWithoutIdentityAndReadsNothing()
    {
        using var f = new Fixture();
        var contributor = DiagnosticContributors.Create(new Provider(f.Hud, f.Settings)).Single(item => item.FeatureIds.Contains("minimap-layout"));
        Assert.Equal(DiagnosticStatus.Waiting, contributor.Collect("minimap-layout").Status);
        f.Bind(11, 1);
        var (reads, windows) = (f.Reads, f.Windows);
        var result = contributor.Collect("minimap-layout");
        Assert.Equal(DiagnosticStatus.Healthy, result.Status);
        Assert.Equal((true, -2, 2, true), (result.Facts["gameSettingsRead"], result.Facts["uiSizeStep"], result.Facts["charactersWithMinimap"], result.Facts["currentCharacterKnown"]));
        Assert.Equal(("Read", false), (result.Facts["gameSettingsFile"], result.Facts["gameSettingsChosen"]));
        Assert.DoesNotContain("Synthetic", System.Text.Json.JsonSerializer.Serialize(result));
        Assert.Equal((reads, windows), (f.Reads, f.Windows));
        f.File = GameHudFile.Settings(-2, (11, GameHudFile.Character(GameHudFile.Hud(hide: true))));
        Assert.True(f.Hud.Refresh());
        Assert.Equal(DiagnosticStatus.Warning, contributor.Collect("minimap-layout").Status);
    }

    [Theory]
    [InlineData("en", "Refresh Game Settings", "UI size: Smaller", "from the game")]
    [InlineData("de", "Spieleinstellungen aktualisieren", "UI-Größe: Sehr klein", "aus dem Spiel")]
    public async Task TheOptionsShowTheButtonTheUiSizeAndTheOrigin(string language, string button, string size, string origin)
    {
        var previous = UiText.Language;
        using var f = new Fixture();
        f.Bind(11, 1);
        using var capture = new GameCaptureService();
        using var tracking = new MapTrackingService(f.Settings, new ProgressService(), capture, hud: f.Hud);
        try
        {
            UiText.Language = language;
            await using var services = new ServiceCollection().AddSingleton(tracking).BuildServiceProvider();
            await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);
            var html = await renderer.Dispatcher.InvokeAsync(async () => System.Net.WebUtility.HtmlDecode(
                (await renderer.RenderComponentAsync<GameSettingsRefresh>(ParameterView.FromDictionary(new Dictionary<string, object?> { ["Hud"] = f.Hud }))).ToHtmlString()
                + (await renderer.RenderComponentAsync<MapRegionPicker>()).ToHtmlString()));
            Assert.Contains(button, html); Assert.Contains(size, html); Assert.Contains(origin, html);
        }
        finally { UiText.Language = previous; }
    }

    private sealed class Provider(params object[] services) : IServiceProvider
    {
        public object? GetService(Type type) => services.FirstOrDefault(type.IsInstanceOfType);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "soulcrest-hud-" + Guid.NewGuid().ToString("N"));
        private readonly byte[]? _settings = System.IO.File.Exists(AppPaths.SettingsFile) ? System.IO.File.ReadAllBytes(AppPaths.SettingsFile) : null;
        public SettingsService Settings { get; } = new();
        public ExplorationService Exploration { get; }
        public GameHudService Hud { get; }
        public GameHudSettings? File { get; set; } = GameHudFile.Settings(-2, (11, GameHudFile.Character(GameHudFile.Hud())),
            (12, GameHudFile.Character(GameHudFile.Hud(x: -28.25, y: 90, width: 590, height: 506))));
        public Rectangle? Window { get; set; } = new(0, 0, 2560, 1440);
        public bool TitleBar { get; set; }
        public int Reads { get; private set; }
        public int Windows { get; private set; }
        public int Changes { get; private set; }

        public Fixture(Rectangle? shared = null, bool file = true)
        {
            if (!file) File = null;
            Directory.CreateDirectory(_folder);
            Settings.Current.MapRegion = shared;
            (Settings.Current.PlayerAnchorX, Settings.Current.PlayerAnchorY) = (.5, .5);
            Exploration = new(Path.Combine(_folder, "exploration.json"), []);
            Hud = new(Settings, Exploration, () => { Reads++; return File; }, () => { Windows++; return Window; }, () => TitleBar);
            Hud.Changed += () => Changes++;
        }

        public void Bind(long character, long generation) =>
            Exploration.BindNetworkContext(new(new(character, 7, 1, "Synthetic " + character), generation, 1, DateTimeOffset.UnixEpoch));

        public GameHudService Restart(Rectangle? window) =>
            new(Settings, new ExplorationService(Path.Combine(_folder, "exploration.json"), []), () => File, () => window);

        public void Dispose()
        {
            Hud.Dispose();
            if (_settings is null) System.IO.File.Delete(AppPaths.SettingsFile); else System.IO.File.WriteAllBytes(AppPaths.SettingsFile, _settings);
            Directory.Delete(_folder, recursive: true);
        }
    }
}
