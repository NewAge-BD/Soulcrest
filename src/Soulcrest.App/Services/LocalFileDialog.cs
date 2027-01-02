using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Soulcrest.App.Services;

/// <summary>The Windows dialog for choosing one existing file. It needs STA; its own thread keeps the WebView responsive.</summary>
internal static class LocalFileDialog
{
    /// <param name="folder">Folder shown first; null leaves it to Windows.</param>
    /// <returns>The full path, or null when the player cancels.</returns>
    internal static Task<string?> ChooseAsync(string title, string filter, string? folder = null)
    {
        var owner = GetActiveWindow();
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var dialog = new OpenFileDialog
                {
                    Title = title, Filter = filter, CheckFileExists = true, CheckPathExists = true, Multiselect = false, RestoreDirectory = true,
                    InitialDirectory = folder ?? "",
                };
                var selected = dialog.ShowDialog(owner == 0 ? null : new DialogOwner(owner)) == DialogResult.OK;
                result.TrySetResult(selected ? Path.GetFullPath(dialog.FileName) : null);
            }
            catch (Exception error) { result.TrySetException(error); }
        }) { IsBackground = true, Name = "Soulcrest file picker" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private sealed record DialogOwner(nint Handle) : IWin32Window;
    [DllImport("user32.dll")]
    private static extern nint GetActiveWindow();
}
