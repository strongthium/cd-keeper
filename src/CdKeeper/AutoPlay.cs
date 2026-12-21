using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Strongthium.CdKeeper.App;

/// <summary>
/// Keeps Windows' AutoPlay from asking what to do with each disc put in, while CD Keeper's window is the one in front:
/// Windows asks the window in front, with the "QueryCancelAutoPlay" message, whether to show it, and a 1 says no.
/// </summary>
internal static partial class AutoPlay
{
    public static void Quiet(Window window)
    {
        var message = RegisterWindowMessage("QueryCancelAutoPlay");
        if (message == 0) return;
        window.SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(window) is not HwndSource source) return;
            source.AddHook((nint hwnd, int msg, nint wParam, nint lParam, ref bool handled) =>
            {
                if (msg != message) return 0;
                handled = true;
                return 1;
            });
        };
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);
}
