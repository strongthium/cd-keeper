using System.IO.Pipes;
using System.Security.Principal;
using System.Windows;

namespace Strongthium.CdKeeper.App;

/// <summary>
/// The command line: <c>--minimized</c> starts in the tray, without the window; <c>--sample</c> shows made-up drives
/// and discs instead of the PC's own (for the README's pictures, and nothing is read, written or asked);
/// <c>--theme light|dark</c> sets the look rather than following Windows; <c>--page discs|queue|kept|tags|settings</c>
/// opens on that page; <c>--about</c> opens the About window as well; <c>--pick</c> opens the window for picking the first
/// disc in Needs tags; <c>--settings file</c> reads and writes another settings file; <c>--data folder</c> keeps the
/// settings, the library of kept discs and the cache in that folder instead (to try CD Keeper without touching your own).
/// <c>--wait-for pid</c> is how an update starts the new program.
/// </summary>
internal static class Program
{
    public static bool Sample { get; private set; }
    public static bool StartMinimized { get; private set; }
    public static string? StartPage { get; private set; }
    public static bool ShowAbout { get; private set; }
    public static bool ShowPick { get; private set; }
    public static string SettingsPath { get; private set; } = Settings.DefaultPath;

    /// <summary>Started with <c>--data</c>: an update starts the new program with it too.</summary>
    public static bool OwnDataFolder { get; private set; }

    /// <summary>Where the library and the cache are: %LocalAppData%\cd-keeper, or the folder <c>--data</c> gives.</summary>
    public static string DataFolder { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "cd-keeper");

    // One a user and data folder (and one for the sample, which reads and saves nothing).
    private static string PipeName => "strongthium-cd-keeper-" + Environment.UserName + (Sample ? "-sample" : "-" +
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(DataFolder.ToUpperInvariant())))[..16]);

    [STAThread]
    private static int Main(string[] args)
    {
        string? theme = null;
        int? waitFor = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--sample": Sample = true; break;
                case "--minimized": StartMinimized = true; break;
                case "--about": ShowAbout = true; break;
                case "--pick": ShowPick = true; break;
                case "--theme" when i + 1 < args.Length: theme = args[++i]; break;
                case "--page" when i + 1 < args.Length: StartPage = args[++i]; break;
                case "--settings" when i + 1 < args.Length: SettingsPath = Path.GetFullPath(args[++i]); break;
                case "--data" when i + 1 < args.Length:
                    DataFolder = Path.GetFullPath(args[++i]);
                    SettingsPath = Path.Combine(DataFolder, "settings.json");
                    OwnDataFolder = true;
                    break;
                case "--wait-for" when i + 1 < args.Length && int.TryParse(args[i + 1], out var pid):
                    waitFor = pid;
                    i++;
                    break;
            }
        }

        // Updated: the copy that started this one is quitting, and its file can go once it has.
        Updater.Tidy(waitFor);

        // One copy at a time: two would both read every disc put in. Starting it again shows the copy that's running.
        FileStream? instanceLock = null;
        if (!Sample)
        {
            try
            {
                Directory.CreateDirectory(DataFolder);
                instanceLock = new FileStream(Path.Combine(DataFolder, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                if (!StartMinimized) SignalRunningCopy();
                return 0;
            }
        }

        // An empty drive is ordinary here: Windows mustn't ask "Insert a disc into drive F:" for it.
        Drives.DriveErrors.Quiet();

        using (instanceLock)
        {
            var app = new App();
            app.InitializeComponent();
            app.ThemeMode = theme switch
            {
                "light" => ThemeMode.Light,
                "dark" => ThemeMode.Dark,
                _ => ThemeMode.System,
            };
            return app.Run();
        }
    }

    private static void SignalRunningCopy()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.None);
            client.Connect(2000);
            client.WriteByte(1);
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or UnauthorizedAccessException)
        {
            // The other copy is starting or closing; nothing to show.
        }
    }

    /// <summary>Calls <paramref name="show"/> each time CD Keeper is started again while this copy runs.</summary>
    public static void ListenForOtherCopies(Action show)
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.ReadWrite, System.Security.AccessControl.AccessControlType.Allow));
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, security);
                    server.WaitForConnection();
                    if (server.ReadByte() == 1) show();
                }
                catch (IOException)
                {
                    Thread.Sleep(1000);
                }
            }
        }) { IsBackground = true, Name = "cd-keeper pipe" };
        thread.Start();
    }
}
