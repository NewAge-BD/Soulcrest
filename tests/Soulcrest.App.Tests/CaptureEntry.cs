using SharpPcap;
using Soulcrest.App.Network;

namespace Soulcrest.App.Tests;

/// <summary>Puts the reception into the state it has after opening a device, without opening one.</summary>
internal static class CaptureEntry
{
    internal static void Attach(this GameTrafficCapture capture, CaptureTarget target, ILiveDevice? device = null)
    {
        capture._target = target;
        capture._installedCoverage = target.RemoteEndpoints;
        capture._device = device;
    }

    /// <summary>A closed capture without its other consequences: older facts must lose their authority from this alone.</summary>
    internal static void NextGeneration(this GameTrafficCapture capture) => capture._generation++;
}
