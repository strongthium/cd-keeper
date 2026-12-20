using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Strongthium.CdKeeper.App;

public sealed partial class App : Application
{
    public static ImageSource Icon { get; } = BitmapFrame.Create(new Uri("pack://application:,,,/cd-keeper;component/Assets/cd-keeper.png"));

    /// <summary>The settings, read once at the start; every page changes these and saves them.</summary>
    public static Settings Settings { get; private set; } = new();

    /// <summary>Why the settings file couldn't be read, when it couldn't: shown on the Settings page.</summary>
    public static string? SettingsProblem { get; private set; }

    /// <summary>Saves the settings; the sample never writes anything.</summary>
    public static void SaveSettings()
    {
        if (!Program.Sample) Settings.Save(Program.SettingsPath);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!Program.Sample)
        {
            Settings = Settings.Load(Program.SettingsPath, out var problem);
            SettingsProblem = problem;
        }
        // The sample shows nothing of this PC's: a made-up music folder, too.
        else Settings = new Settings { MusicFolder = @"D:\Music" };
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
