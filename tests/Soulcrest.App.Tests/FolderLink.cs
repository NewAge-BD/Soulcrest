using System.Diagnostics;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>A folder that only points to another one (junction, needs no administrator rights).</summary>
internal sealed class FolderLink : IDisposable
{
    private readonly string _path;

    public FolderLink(string path, string target)
    {
        _path = path;
        using var create = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{path}\" \"{target}\"") { CreateNoWindow = true })!;
        create.WaitForExit();
        Assert.True(Directory.Exists(path));
    }

    /// <summary>Removes the link itself, not its target.</summary>
    public void Dispose() { if (Directory.Exists(_path)) Directory.Delete(_path); }
}
