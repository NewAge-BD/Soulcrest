namespace Soulcrest.App.Services;

/// <summary>
/// The rules for files with recordings of the player: only local regular paths. A network drive, an alternate data stream or a
/// link that leads to another folder is refused with <see cref="InvalidDataException"/>, so that nothing outside is read,
/// overwritten or deleted.
/// </summary>
internal static class SafeStorage
{
    /// <summary>The path itself and every folder above it. What does not exist yet is fine.</summary>
    public static void Check(string path)
    {
        var root = Path.GetPathRoot(path)!;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path[root.Length..].Contains(':') || new DriveInfo(root).DriveType == DriveType.Network)
            throw new InvalidDataException("Recordings need a local regular path.");
        for (string? current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(current); }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { continue; }
            RejectLink(attributes);
        }
    }

    /// <summary>Like <see cref="Check"/>, and there is no folder in place of the file.</summary>
    public static void CheckFile(string path)
    {
        Check(path);
        if (Directory.Exists(path)) throw new InvalidDataException("A folder stands where a recording belongs.");
    }

    /// <summary>For an entry directly below a folder that <see cref="Check"/> has just accepted.</summary>
    public static void CheckEntry(string path) => RejectLink(File.GetAttributes(path));

    /// <summary>A folder with everything in it, before it is moved or deleted.</summary>
    public static void CheckTree(string directory)
    {
        Check(directory);
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            CheckEntry(path);
            if (Directory.Exists(path)) CheckTree(path);
        }
    }

    /// <summary>The checked path of an entry below <paramref name="parent"/>; a name can never lead out of it.</summary>
    public static string Child(string parent, string name)
    {
        var path = Path.GetFullPath(Path.Combine(parent, name));
        if (!path.StartsWith(parent.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The path leaves its storage folder.");
        Check(path);
        return path;
    }

    /// <summary>
    /// Replaces the file as a whole: after an error the former content is still there. Returns once the disk has the new one.
    /// The caller decides about another try (<see cref="JsonFile.Retry"/>).
    /// </summary>
    public static void Write(string path, byte[] bytes, Action<string, string>? replace = null)
    {
        CheckFile(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(bytes); stream.Flush(flushToDisk: true); }
            CheckFile(path); CheckFile(temporary);
            if (replace is null) File.Move(temporary, path, overwrite: true); else replace(temporary, path);
        }
        finally
        {
            try { Check(temporary); File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
    }

    private static void RejectLink(FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Links are no valid storage for recordings.");
    }
}
