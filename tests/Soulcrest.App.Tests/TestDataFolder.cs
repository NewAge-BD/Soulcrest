using System.Runtime.CompilerServices;

// Tests share process-wide environment, UI language and a redirected data folder.
// Run them serially so one fixture cannot replace another fixture's profile/map context.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace Soulcrest.App.Tests;

/// <summary>
/// Every test of this assembly works on a temporary data folder, never on the user's
/// %LOCALAPPDATA%\Soulcrest: tests like MapTargetsTests delete files there, and test order decided
/// before whether the redirect of another test class was already in place.
/// </summary>
internal static class TestDataFolder
{
    [ModuleInitializer]
    internal static void Redirect()
    {
        // Fail native callback regressions in the test host instead of opening modal JIT dialogs on the user desktop.
        System.Windows.Forms.Application.SetUnhandledExceptionMode(System.Windows.Forms.UnhandledExceptionMode.ThrowException, threadScope: false);
        if (Environment.GetEnvironmentVariable("SOULCREST_DATA") is { Length: > 0 } given)
        {
            // A folder that did not exist yet failed only the first test: its cleanup deletes a file in it.
            Directory.CreateDirectory(given);
            return;
        }
        var folder = Path.Combine(Path.GetTempPath(), "soulcrest-tests-" + Environment.ProcessId);
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable("SOULCREST_DATA", folder);
    }
}
