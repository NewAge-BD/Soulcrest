namespace Soulcrest.App.Services;

/// <summary>Saved sessions, one folder each, named with the session ID.</summary>
internal sealed class SessionFolders
{
    private const string Deleted = ".deleted-";
    private readonly Action<string, string> _move;
    private readonly Action<string> _delete;

    public SessionFolders(string root, Action<string, string>? move = null, Action<string>? delete = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
        _move = move ?? Directory.Move; _delete = delete ?? (path => Directory.Delete(path, recursive: true));
        SafeStorage.Check(Root);
    }

    public string Root { get; }

    public static bool ValidId(string id) => Guid.TryParseExact(id, "N", out var guid) && guid != Guid.Empty;

    /// <summary>The checked folder of one session, which need not exist.</summary>
    public string Of(string id) => ValidId(id) ? SafeStorage.Child(Root, id) : throw new InvalidDataException("Invalid local session GUID.");

    /// <summary>All folders with a session ID, in a fixed order. They are not checked yet.</summary>
    public IEnumerable<string> All() => Directory.EnumerateDirectories(Root).Where(directory => ValidId(Path.GetFileName(directory))).Order(StringComparer.Ordinal);

    /// <summary>Renaming the folder deletes the session. Files that cannot be removed then wait for <see cref="CleanUp"/>.</summary>
    /// <returns>Whether files are still waiting.</returns>
    public bool Delete(string id)
    {
        var directory = Of(id);
        if (!Directory.Exists(directory)) return false;
        SafeStorage.CheckTree(directory);
        var deleted = SafeStorage.Child(Root, Deleted + Guid.NewGuid().ToString("N"));
        _move(directory, deleted);
        return !Remove(deleted);
    }

    /// <summary>Removes what earlier deletions left behind.</summary>
    /// <returns>Whether files are still waiting.</returns>
    public bool CleanUp()
    {
        var waiting = false;
        foreach (var directory in Directory.EnumerateDirectories(Root, Deleted + "*"))
            if (ValidId(Path.GetFileName(directory)[Deleted.Length..])) waiting |= !Remove(directory);
        return waiting;
    }

    private bool Remove(string directory)
    {
        try { SafeStorage.CheckTree(directory); _delete(directory); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }
}
