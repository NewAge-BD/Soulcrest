using Microsoft.Extensions.DependencyInjection;
using Soulcrest.App.Services;
using Soulcrest.Core.Progress;
using Xunit;

namespace Soulcrest.App.Tests;

/// <summary>
/// The pet overlay only opens for a soul that was really picked up. This sends one the way the network source does and then
/// puts the shared progress files back, so that the next test starts with the same collection.
/// </summary>
internal static class SoulPickup
{
    private const int UnknownPet = 999_999;
    private static long _sequence;

    internal static void Receive(MainForm host)
    {
        string[] files = [AppPaths.ProgressFile, Path.Combine(AppPaths.DataDirectory, "events.jsonl")];
        Assert.StartsWith(Path.GetTempPath(), AppPaths.DataDirectory, StringComparison.OrdinalIgnoreCase);
        var before = files.Select(path => File.Exists(path) ? File.ReadAllBytes(path) : null).ToArray();
        var progress = host.Services.GetRequiredService<ProgressService>();
        var context = new PetProgressContext(1, Interlocked.Increment(ref _sequence), DateTimeOffset.Now);
        Assert.True(progress.BindPetSession(context));
        Assert.True(progress.ApplyPetGain([new(UnknownPet, 1)], context));
        for (var index = 0; index < files.Length; index++)
            if (before[index] is { } bytes) File.WriteAllBytes(files[index], bytes);
            else File.Delete(files[index]);
    }
}
