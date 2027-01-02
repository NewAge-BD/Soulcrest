namespace Soulcrest.App.Services;

/// <summary>
/// Where the minimap area comes from. Shared is the single area marked for all characters in older versions, Default the game's own place for a
/// character that its file does not list.
/// </summary>
public enum MinimapSource { None, Shared, Saved, Game, Manual, Default }

public sealed record MinimapPlace(Rectangle? Area, double AnchorX, double AnchorY, MinimapSource Source);

/// <summary>
/// UI size and minimap place from the game's settings file. The file is read when Soulcrest starts and on
/// "Refresh Game Settings", never in between (user decision 2027-01-01). A new character or window only recalculates.
/// </summary>
public sealed class GameHudService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly ExplorationService _exploration;
    private readonly Func<string?, GameHudReading> _read;
    private readonly Func<Rectangle?> _window;
    private readonly Func<bool> _titleBar;
    private readonly object _gate = new();
    private GameHudSettings? _game;
    private volatile GameHudFileState _fileState;
    private MinimapOwner _owner;
    private Rectangle? _gameWindow;
    private Rectangle? _shared;
    private volatile MinimapPlace _place = new(null, .5, .5, MinimapSource.None);

    public GameHudService(SettingsService settings, ExplorationService exploration)
        : this(settings, exploration,
            // The self-test starts beside a running game and must not write its place into the profile.
            chosen => SmokeTest.Enabled ? new(null, GameHudFileState.Missing) : GameHudSettings.Read(chosen, GameHudSettings.SearchFolder),
            () => SmokeTest.Enabled ? null : Capture.MonitorCapture.GameWindowBounds(), Capture.MonitorCapture.GameWindowHasTitleBar) { }

    internal GameHudService(SettingsService settings, ExplorationService exploration, Func<GameHudSettings?> read, Func<Rectangle?> window, Func<bool>? titleBar = null)
        : this(settings, exploration, _ => read() is { } game ? new(game, GameHudFileState.Read) : new(null, GameHudFileState.Missing), window, titleBar) { }

    /// <param name="read">Reads the file once; the argument is the one chosen by the player, null to search for it.</param>
    internal GameHudService(SettingsService settings, ExplorationService exploration, Func<string?, GameHudReading> read, Func<Rectangle?> window, Func<bool>? titleBar = null)
    {
        (_settings, _exploration, _read, _window, _titleBar) = (settings, exploration, read, window, titleBar ?? (() => false));
        (_game, _fileState) = read(settings.Current.GameSettingsFile);
        Apply(force: true);
        exploration.Changed += CharacterChanged;
        settings.Changed += SettingsChanged;
    }

    public event Action? Changed;

    public MinimapPlace Minimap => _place;
    /// <summary>Known UI size of the game (0.9375 to 1.25), otherwise null.</summary>
    public double? UiScale => Volatile.Read(ref _game)?.UiScale;
    /// <summary>The UI size for recognising game windows; null in windows whose scaling is not proven, which then search as before.</summary>
    public double? UiScaleFor(Size window) => IsKnown(window) ? UiScale : null;
    // A wide window with a title bar has a known shape, but its picture is shifted and the game draws fewer lines.
    private bool IsKnown(Size window) => GameHudSettings.IsKnownWindow(window) && !_titleBar();
    /// <summary>Size of the game's own controls in this window; an unknown UI size counts as 1.</summary>
    internal double ControlScale(Size window) => window.Height / 1440.0 * (UiScale ?? 1);
    public int? UiSizeStep => Volatile.Read(ref _game)?.UiSizeStep;
    public bool FileRead => Volatile.Read(ref _game) is not null;
    /// <summary>How the last look at the file ended. Values read earlier stay in use.</summary>
    public GameHudFileState FileState => _fileState;
    /// <summary>The file the player has pointed to, null while Soulcrest searches for it.</summary>
    public string? ChosenFile => _settings.Current.GameSettingsFile;
    public int KnownCharacters => Volatile.Read(ref _game)?.Minimaps.Count ?? 0;
    /// <summary>The game has a minimap place for the current character, whether or not it is in use.</summary>
    public bool GameKnowsCharacter { get { lock (_gate) return _owner.CharacterId is { } id && _game?.Minimaps.ContainsKey(id) == true; } }
    public bool MinimapHidden { get { lock (_gate) return _owner.CharacterId is { } id && _game?.Minimaps.GetValueOrDefault(id)?.Hidden == true; } }

    /// <summary>
    /// Button "Refresh Game Settings": reads the file again. False when it cannot be read; the values known so far stay.
    /// </summary>
    public bool Refresh()
    {
        return Take(_read(ChosenFile));
    }

    /// <summary>
    /// User request 2027-01-02: the player shows where the file is. Only a file with the exact name is opened, and it is kept only
    /// when it can be read.
    /// </summary>
    public GameHudFileState ChooseFile(string path)
    {
        if (!GameHudSettings.IsSettingsFile(path)) return GameHudFileState.WrongFile;
        var reading = _read(path);
        if (reading.Game is null) return reading.State;
        _settings.Update(s => s.GameSettingsFile = path);
        Take(reading);
        return GameHudFileState.Read;
    }

    /// <summary>Forgets the chosen file and searches the save folders of the game again.</summary>
    public bool SearchFile()
    {
        _settings.Update(s => s.GameSettingsFile = null);
        return Refresh();
    }

    private bool Take(GameHudReading reading)
    {
        _fileState = reading.State;
        if (reading.Game is not { } game) return false;
        bool changed;
        lock (_gate)
        {
            changed = _game?.UiSizeStep != game.UiSizeStep;
            Volatile.Write(ref _game, game);
        }
        if (Apply(force: true) || changed) SafeEvent.Raise(Changed, "Spieleinstellungen");
        return true;
    }

    /// <summary>Cheap check for a changed game window while the tracking runs; it never reads the file.</summary>
    internal void UpdateWindow() { if (Apply(force: false)) SafeEvent.Raise(Changed, "Minimap-Position"); }

    /// <summary>A marked area wins for this character. Only without the game's file it also serves all others, as before.</summary>
    public void Mark(Rectangle area)
    {
        var place = _place;
        string profile;
        lock (_gate) profile = (_owner = _exploration.CurrentMinimapOwner()).ProfileId;
        var centred = place.Source is MinimapSource.Game or MinimapSource.Saved or MinimapSource.Default;
        _exploration.SaveMinimap(profile, CharacterMinimap.From(area, manual: true) with
        { AnchorX = centred ? null : place.AnchorX, AnchorY = centred ? null : place.AnchorY });
        if (!FileRead) _settings.Update(s => s.MapRegion = area);
        if (Apply(force: true)) SafeEvent.Raise(Changed, "Minimap-Position");
    }

    /// <summary>Gives up the marked area of this character in favour of the place from the game.</summary>
    public bool UseGamePlace()
    {
        lock (_gate)
        {
            _owner = _exploration.CurrentMinimapOwner();
            if (FromGame(_window()) is not { } area) return false;
            _exploration.SaveMinimap(_owner.ProfileId, CharacterMinimap.From(area, manual: false));
        }
        if (Apply(force: true)) SafeEvent.Raise(Changed, "Minimap-Position");
        return true;
    }

    public void SetAnchor(double x, double y)
    {
        (x, y) = (Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));
        var owner = _exploration.CurrentMinimapOwner();
        if (owner.Minimap is { } saved) _exploration.SaveMinimap(owner.ProfileId, saved with { AnchorX = x, AnchorY = y });
        else _settings.Update(s => (s.PlayerAnchorX, s.PlayerAnchorY) = (x, y));
        if (Apply(force: true)) SafeEvent.Raise(Changed, "Spielerposition");
    }

    // Progress messages raise this often; only another character or an edited place needs work. Without any area the game
    // may have started after Soulcrest: then its window is looked at as well.
    private void CharacterChanged()
    {
        var owner = _exploration.CurrentMinimapOwner();
        bool same;
        lock (_gate) same = owner == _owner;
        if (same && _place.Area is not null) return;
        if (Apply(force: !same)) SafeEvent.Raise(Changed, "Minimap-Position");
    }

    private void SettingsChanged()
    {
        lock (_gate) if (_settings.Current.MapRegion == _shared) return;
        if (Apply(force: true)) SafeEvent.Raise(Changed, "Minimap-Position");
    }

    private bool Apply(bool force)
    {
        var window = _window();
        lock (_gate)
        {
            // Without a game window the last place stays valid; the profile keeps it across restarts.
            if (!force && (window is null || window == _gameWindow)) return false;
            _gameWindow = window; // a place chosen without a window is checked again as soon as there is one
            _owner = _exploration.CurrentMinimapOwner();
            _shared = _settings.Current.MapRegion;
            var next = Choose(window);
            if (next == _place) return false;
            _place = next;
            return true;
        }
    }

    private Rectangle? FromGame(Rectangle? window) =>
        window is { } bounds && _owner.CharacterId is { } id && IsKnown(bounds.Size) ? _game?.MinimapArea(id, bounds) : null;

    private MinimapPlace Choose(Rectangle? window)
    {
        if (_owner.Minimap is { Manual: true } marked) return Place(marked, MinimapSource.Manual);
        if (FromGame(window) is { } area && !MarksAnotherMap(area))
        {
            var saved = CharacterMinimap.From(area, manual: false) with { AnchorX = _owner.Minimap?.AnchorX, AnchorY = _owner.Minimap?.AnchorY };
            if (saved != _owner.Minimap)
            {
                _exploration.SaveMinimap(_owner.ProfileId, saved);
                _owner = _owner with { Minimap = saved };
            }
            return Place(saved, MinimapSource.Game);
        }
        if (_owner.Minimap is { } last) return Place(last, MinimapSource.Saved);
        // Not kept in the profile: as soon as the game's file lists the character, its own place counts.
        var standard = _shared is null && window is { } bounds && _owner.CharacterId is { } id && IsKnown(bounds.Size) ? _game?.DefaultMinimapArea(id, bounds) : null;
        return new(_shared ?? standard, _settings.Current.PlayerAnchorX, _settings.Current.PlayerAnchorY,
            _shared is not null ? MinimapSource.Shared : standard is not null ? MinimapSource.Default : MinimapSource.None);
    }

    /// <summary>
    /// Some players deliberately marked the large see-through map. An older shared area that mostly misses the minimap
    /// therefore stays until the player switches over in the options.
    /// </summary>
    private bool MarksAnotherMap(Rectangle minimap)
    {
        if (_owner.Minimap is not null || _shared is not { } shared) return false;
        var common = Rectangle.Intersect(minimap, shared);
        return (long)common.Width * common.Height * 2 < Math.Min((long)minimap.Width * minimap.Height, (long)shared.Width * shared.Height);
    }

    private static MinimapPlace Place(CharacterMinimap minimap, MinimapSource source) =>
        new(minimap.Area, minimap.AnchorX ?? .5, minimap.AnchorY ?? .5, source);

    public void Dispose()
    {
        _exploration.Changed -= CharacterChanged;
        _settings.Changed -= SettingsChanged;
    }
}
