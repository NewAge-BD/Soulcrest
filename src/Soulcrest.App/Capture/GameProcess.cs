using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Soulcrest.App.Capture;

/// <summary>How the running game was recognised (diagnosis).</summary>
internal enum GameProcessEvidence { None, Name, Window, Folder }

/// <summary>
/// Finds the processes of the Aion 2 client. The official client is AION2.exe; other builds of the same client may use
/// another file name, but keep the Unreal game window with the AION2 title or the install folder. Only the process list,
/// window titles and file paths are read, never the process memory.
/// </summary>
internal static class GameProcess
{
    private const int ScanMs = 2000;
    private static readonly string[] Names = ["AION2", "Aion2-Win64-Shipping"];
    private static readonly object Gate = new();
    private static IReadOnlySet<int> _scanned = new HashSet<int>();
    private static GameProcessEvidence _scanEvidence;
    private static long _scannedAt;
    private static bool _hasScan;

    internal static GameProcessEvidence Evidence { get; private set; }

    internal static bool IsKnownName(string? name) =>
        name is not null && Names.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Title of the game's own Unreal window. Tools about the game do not use that window class.</summary>
    internal static bool IsGameTitle(string? title) => title?.Trim() is { } text &&
        (text.Equals("AION2", StringComparison.OrdinalIgnoreCase) || text.Equals("AION 2", StringComparison.OrdinalIgnoreCase));

    /// <summary>...\Aion2\Binaries\Win64\*.exe: the folder of the packaged game, independent of the file name.</summary>
    internal static bool IsGamePath(string? path) => path is not null &&
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
        Path.GetDirectoryName(path)?.EndsWith(@"\Aion2\Binaries\Win64", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Process ids of the game; empty when it does not run.</summary>
    internal static HashSet<int> FindIds()
    {
        var ids = new HashSet<int>();
        foreach (var process in Process.GetProcesses())
            using (process)
                if (NameOf(process) is { } name && IsKnownName(name)) ids.Add(process.Id);
        var named = ids.Count > 0;
        lock (Gate)
        {
            // Callers ask up to ten times per second; the wider search is only needed now and then.
            if (!_hasScan || Environment.TickCount64 - _scannedAt >= ScanMs)
            {
                (_scanned, _scanEvidence) = Scan(named);
                _scannedAt = Environment.TickCount64;
                _hasScan = true;
            }
            ids.UnionWith(_scanned);
            Evidence = named ? GameProcessEvidence.Name : _scanned.Count > 0 ? _scanEvidence : GameProcessEvidence.None;
        }
        return ids;
    }

    private static string? NameOf(Process process)
    {
        try { return process.ProcessName; }
        catch (InvalidOperationException) { return null; } // ended while it was listed
    }

    private static readonly RecentProcessIds Recent = new(FindIds);

    /// <summary>Asked for every tracked frame, so it must not list all processes each time.</summary>
    internal static bool IsForeground()
    {
        var window = GetForegroundWindow();
        return window != 0 && GetWindowThreadProcessId(window, out var id) != 0 && Recent.Contains((int)id);
    }

    private static (IReadOnlySet<int> Ids, GameProcessEvidence Evidence) Scan(bool named)
    {
        var ids = new HashSet<int>();
        var title = new StringBuilder(64);
        for (nint window = 0; (window = FindWindowEx(0, window, "UnrealWindow", null)) != 0;)
        {
            title.Clear();
            if (GetWindowText(window, title, title.Capacity) > 0 && IsGameTitle(title.ToString()) &&
                GetWindowThreadProcessId(window, out var id) != 0)
                ids.Add((int)id);
        }
        if (ids.Count > 0 || named) return (ids, GameProcessEvidence.Window);
        foreach (var process in Process.GetProcesses())
            using (process)
                if (IsGamePath(ImagePath(process.Id))) ids.Add(process.Id);
        return (ids, GameProcessEvidence.Folder);
    }

    private static string? ImagePath(int processId)
    {
        // Query-limited access also works for a game started as administrator.
        var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)processId);
        if (handle == 0) return null;
        try
        {
            var path = new StringBuilder(1024);
            var length = (uint)path.Capacity;
            return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string className, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder text, int capacity);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder path, ref uint length);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}

/// <summary>Remembers one process search for <see cref="KeepMs"/>.</summary>
internal sealed class RecentProcessIds(Func<IReadOnlySet<int>> find, Func<long>? clock = null)
{
    internal const int KeepMs = 2000;
    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private readonly object _gate = new();
    private IReadOnlySet<int>? _ids;
    private long _at;

    internal bool Contains(int id)
    {
        lock (_gate)
        {
            if (_ids is null || _clock() - _at >= KeepMs) (_ids, _at) = (find(), _clock());
            return _ids.Contains(id);
        }
    }
}
