using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Line;

namespace Strongthium.CdKeeper.App;

public sealed partial class App : Application
{
    public static ImageSource Icon { get; } = BitmapFrame.Create(new Uri("pack://application:,,,/cd-keeper;component/Assets/cd-keeper.png"));

    /// <summary>The settings, shared with every drive's line; the sample saves nothing.</summary>
    public static SettingsStore Store { get; private set; } = new(new Settings(), null);

    public static Settings Settings => Store.Settings;

    /// <summary>Why the settings file couldn't be read, when it couldn't: shown on the Settings page.</summary>
    public static string? SettingsProblem { get; private set; }

    /// <summary>The line: every drive, and what's on its way. Null in the sample, which reads nothing.</summary>
    public static Keeper? Keeper { get; private set; }

    public static Library? Library { get; private set; }

    public static void SaveSettings() => Store.Save();


    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!Program.Sample)
        {
            var settings = Settings.Load(Program.SettingsPath, out var problem);
            SettingsProblem = problem;
            Store = new SettingsStore(settings, Program.SettingsPath);
            Library = new Library(Path.Combine(Program.DataFolder, "library.json"));
            Keeper = new Keeper(Store, Library, Updater.NewClient("cd-keeper"), Path.Combine(Program.DataFolder, "cache"), WindowsDrive.FindAll(includeVirtual: true));
            Keeper.Start();
        }
        // The sample shows nothing of this PC's: a made-up music folder, too.
        else Store = new SettingsStore(new Settings { MusicFolder = @"D:\Music" }, null);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (Keeper is { } keeper)
        {
            keeper.Dispose();
            foreach (var drive in keeper.Drives) drive.Dispose();
        }
        base.OnExit(e);
    }
}
