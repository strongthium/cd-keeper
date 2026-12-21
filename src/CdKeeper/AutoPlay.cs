using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Interop;

namespace Strongthium.CdKeeper.App;

/// <summary>
/// Keeps Windows' AutoPlay from asking what to do with each disc CD Keeper is about to back up. Windows asks every
/// program that has said it wants to be asked (in the running object table), and the window in front (with the
/// "QueryCancelAutoPlay" message), whether to go ahead; CD Keeper says no for the drives it backs up discs from as
/// they're put in, so it can do that from the tray too.
/// </summary>
internal static partial class AutoPlay
{
    /// <summary>Says no for the window in front, whatever the drive.</summary>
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

    /// <summary>Says no, window or not, for each drive <paramref name="cancel"/> says to (given its root, such as
    /// <c>F:\</c>), until it's disposed. Null if Windows wouldn't take it: then only the window in front says no.</summary>
    public static IDisposable? Listen(Func<string, bool> cancel)
    {
        try
        {
            Marshal.ThrowExceptionForHR(GetRunningObjectTable(0, out var table));
            var id = QueryCancelAutoPlayClass;
            Marshal.ThrowExceptionForHR(CreateClassMoniker(ref id, out var moniker));
            var cookie = table.Register(RegistrationKeepsAlive, new AutoPlayAnswer(cancel), moniker);
            return new Registration(table, cookie);
        }
        catch (COMException)
        {
            return null;
        }
    }

    private const int RegistrationKeepsAlive = 1;
    private static readonly Guid QueryCancelAutoPlayClass = new("331F1768-05A9-4DDD-B86E-DAE34DDC998A");

    private sealed class Registration(IRunningObjectTable table, int cookie) : IDisposable
    {
        public void Dispose() => table.Revoke(cookie);
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);

#pragma warning disable SYSLIB1054 // The running object table and its moniker are COM objects: built-in COM marshals them.
    [DllImport("ole32.dll")]
    private static extern int GetRunningObjectTable(uint reserved, out IRunningObjectTable table);

    [DllImport("ole32.dll")]
    private static extern int CreateClassMoniker(ref Guid id, out IMoniker moniker);
#pragma warning restore SYSLIB1054
}

/// <summary>What Windows asks before AutoPlay: public, as COM sees only public types.</summary>
[ComImport]
[Guid("DDEFE873-6997-4E68-BE26-39B633ADBE12")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IQueryCancelAutoPlay
{
    [PreserveSig]
    int AllowAutoPlay([MarshalAs(UnmanagedType.LPWStr)] string path, uint contentType, [MarshalAs(UnmanagedType.LPWStr)] string label, uint serialNumber);
}

/// <summary>CD Keeper's answer to it, for <see cref="AutoPlay.Listen"/>.</summary>
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
public sealed class AutoPlayAnswer(Func<string, bool> cancel) : IQueryCancelAutoPlay
{
    public int AllowAutoPlay(string path, uint contentType, string label, uint serialNumber)
    {
        try
        {
            return cancel(path) ? 1 : 0;   // S_FALSE cancels it; S_OK lets it go ahead.
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
