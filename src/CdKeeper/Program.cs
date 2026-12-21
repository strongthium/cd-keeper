using System.Windows;

namespace Strongthium.CdKeeper.App;

/// <summary>
/// The command line: <c>--sample</c> shows made-up drives and discs instead of the PC's own (for the README's pictures,
/// and nothing is read, written or asked); <c>--theme light|dark</c> sets the look rather than following Windows;
/// <c>--page discs|queue|kept|tags|settings</c> opens on that page; <c>--about</c> opens the About window as well;
/// <c>--settings file</c> reads and writes another settings file; <c>--data folder</c> keeps the settings, the library of
/// kept discs and the cache in that folder instead (to try CD Keeper without touching your own). <c>--wait-for pid</c> is
/// how an update starts the new program.
/// </summary>
internal static class Program
{
    public static bool Sample { get; private set; }
    public static string? StartPage { get; private set; }
    public static bool ShowAbout { get; private set; }
    public static string SettingsPath { get; private set; } = Settings.DefaultPath;

    /// <summary>Where the library and the cache are: %LocalAppData%\cd-keeper, or the folder <c>--data</c> gives.</summary>
    public static string DataFolder { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "cd-keeper");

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
                case "--about": ShowAbout = true; break;
                case "--theme" when i + 1 < args.Length: theme = args[++i]; break;
                case "--page" when i + 1 < args.Length: StartPage = args[++i]; break;
                case "--settings" when i + 1 < args.Length: SettingsPath = Path.GetFullPath(args[++i]); break;
                case "--data" when i + 1 < args.Length:
                    DataFolder = Path.GetFullPath(args[++i]);
                    SettingsPath = Path.Combine(DataFolder, "settings.json");
                    break;
                case "--wait-for" when i + 1 < args.Length && int.TryParse(args[i + 1], out var pid):
                    waitFor = pid;
                    i++;
                    break;
            }
        }

        // Updated: the copy that started this one is quitting, and its file can go once it has.
        Updater.Tidy(waitFor);

        // An empty drive is ordinary here: Windows mustn't ask "Insert a disc into drive F:" for it.
        Drives.DriveErrors.Quiet();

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
