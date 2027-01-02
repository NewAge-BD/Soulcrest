using System.Text.Json;

namespace Soulcrest.App.Services;

/// <summary>Size and time of a file when it was read. Every later write changes them.</summary>
internal readonly record struct FileStamp(long Length, long WrittenAt)
{
    public static FileStamp Of(FileInfo file) => new(file.Length, file.LastWriteTimeUtc.Ticks);
}

/// <summary>The unchanged content of one session file.</summary>
internal sealed record SessionCopy(string Id, FileStamp Stamp, ReadOnlyMemory<byte> Content)
{
    public bool IsOf(FileInfo file) => file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0 && FileStamp.Of(file) == Stamp;
}

/// <summary>
/// One file with the content of all session files (user request 2027-01-02). Opening a thousand small files takes seconds at a
/// cold start, this one does not. It is only a copy: a session whose own file is newer or gone never comes from here, and
/// without a readable overview every session is read from its own file.
/// </summary>
internal sealed class SessionOverviewFile(string path)
{
    private const long MaximumBytes = 256L * 1024 * 1024;
    private sealed record Head(string Id, long Length, long WrittenAt);
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly HashSet<string> _deleted = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, SessionCopy> Read()
    {
        var copies = new Dictionary<string, SessionCopy>(StringComparer.Ordinal);
        try
        {
            SafeStorage.CheckFile(path);
            if (!File.Exists(path) || new FileInfo(path).Length > MaximumBytes) return copies;
            for (ReadOnlyMemory<byte> rest = File.ReadAllBytes(path); !rest.IsEmpty;)
            {
                var end = rest.Span.IndexOf((byte)'\n');
                if (end < 0 || JsonSerializer.Deserialize<Head>(rest.Span[..end]) is not { } head || !SessionFolders.ValidId(head.Id)
                    || head.Length < 0 || head.Length > rest.Length - end - 1) throw new InvalidDataException("Unreadable session overview.");
                copies[head.Id] = new(head.Id, new(head.Length, head.WrittenAt), rest.Slice(end + 1, (int)head.Length));
                rest = rest[(end + 1 + (int)head.Length)..];
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { copies.Clear(); }
        _ids.Clear(); _ids.UnionWith(copies.Keys);
        return copies;
    }

    /// <summary>A failure costs only time at the next start.</summary>
    public void Write(IReadOnlyCollection<SessionCopy> copies)
    {
        using var content = new MemoryStream();
        foreach (var copy in copies)
        {
            content.Write(JsonSerializer.SerializeToUtf8Bytes(new Head(copy.Id, copy.Stamp.Length, copy.Stamp.WrittenAt))); content.WriteByte((byte)'\n');
            content.Write(copy.Content.Span);
        }
        try
        {
            JsonFile.Retry(() => SafeStorage.Write(path, content.ToArray()));
            _ids.Clear(); _ids.UnionWith(copies.Select(copy => copy.Id));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { LogFile.Error("Session-Übersicht", error); }
    }

    public void Delete(string id) { if (_ids.Contains(id)) _deleted.Add(id); }

    /// <summary>Nothing of a deleted session stays behind. Called once after several deletions; the next start repeats a failed removal.</summary>
    public void RemoveDeleted()
    {
        if (_deleted.Count == 0) return;
        var kept = Read().Values.Where(copy => !_deleted.Contains(copy.Id)).ToArray();
        _deleted.Clear();
        Write(kept);
    }
}
