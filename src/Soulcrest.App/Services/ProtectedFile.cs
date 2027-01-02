using System.Text.Json;

namespace Soulcrest.App.Services;

/// <summary>
/// A file with plans or measurements of the player that is never replaced after it could not be read: a damaged file, or one of a newer version,
/// stays as it is and nothing is saved in this run. <see cref="JsonFile.Load"/> is the other choice, for data that may start empty: it
/// keeps a copy of the damaged file and replaces the file itself.
/// </summary>
/// <param name="path">Null keeps everything in memory only.</param>
internal sealed class ProtectedFile(string? path, long maximumBytes = long.MaxValue)
{
    private volatile bool _rejected, _error;

    /// <summary>The file could not be read, or the last save failed.</summary>
    public bool Error => _error;
    /// <summary>Whether a save reaches the file.</summary>
    public bool Stores => path is not null && !_rejected;

    /// <summary>The saved content; null without a file and when it cannot be used.</summary>
    public T? Load<T>(Func<T, bool> valid) where T : class
    {
        if (path is null) return null;
        try
        {
            if (!File.Exists(path)) return null;
            if (new FileInfo(path).Length <= maximumBytes && JsonSerializer.Deserialize<T>(File.ReadAllText(path)) is { } saved && valid(saved)) return saved;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        Reject();
        return null;
    }

    /// <summary>A part of the loaded content cannot be used. Saving would delete that part, so the file is left alone from now on.</summary>
    public void Reject() => _rejected = _error = true;

    public void Save<T>(T value)
    {
        if (!Stores) return;
        try { JsonFile.Save(path!, value); _error = false; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _error = true; }
    }
}
