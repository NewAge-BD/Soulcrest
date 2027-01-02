using Soulcrest.App.Services;

namespace Soulcrest.App.Tests;

/// <summary>While this lives, no settings can be saved: a folder stands where the file belongs.</summary>
internal sealed class UnwritableSettings : IDisposable
{
    private readonly byte[]? _file = File.Exists(AppPaths.SettingsFile) ? File.ReadAllBytes(AppPaths.SettingsFile) : null;

    public UnwritableSettings()
    {
        File.Delete(AppPaths.SettingsFile);
        Directory.CreateDirectory(AppPaths.SettingsFile);
    }

    public void Dispose()
    {
        Directory.Delete(AppPaths.SettingsFile);
        if (_file is not null) File.WriteAllBytes(AppPaths.SettingsFile, _file);
    }
}
