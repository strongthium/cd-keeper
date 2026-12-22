using System.Media;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Line;
using Forms = System.Windows.Forms;

namespace Strongthium.CdKeeper.App;

/// <summary>
/// Runs the line, in the window and in the tray: closing the window leaves CD Keeper backing up discs (unless that's
/// switched off in Settings), and the tray says when a disc is kept or needs a hand.
/// </summary>
/// <summary>What closing the window does.</summary>
public enum WindowClosing { Hide, Stay, Close }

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

    /// <summary>The discs on their way and done since CD Keeper started, newest first; the sample's in the sample.</summary>
    public static IReadOnlyList<DiscJob> Jobs => Keeper?.Jobs ?? sampleJobs;

    private static List<DiscJob> sampleJobs = [];

    /// <summary>The PC's CD drives, or the sample's.</summary>
    public static IReadOnlyList<ICdDrive> Drives { get; private set; } = [];

    public static new App Current => (App)Application.Current;

    private static readonly HttpClient Http = Updater.NewClient("cd-keeper");

    /// <summary>The owner's music-id server, as the settings say; the sample's made-up one in the sample. Null without an
    /// address that is one.</summary>
    public static MusicIdClient? MusicId() =>
        Program.Sample ? Sample.MusicId() : Settings.MusicIdUri is { } address ? new MusicIdClient(Http, address, Settings.MusicIdKey) : null;

    public static void SaveSettings() => Store.Save();

    private MainWindow? mainWindow;
    private Forms.NotifyIcon? trayIcon;
    private IDisposable? autoPlay;
    private readonly HashSet<DiscJob> told = [];
    private readonly Queue<string> toAsk = new();
    private PickWindow? asking;
    private bool quitting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!Program.Sample)
        {
            var settings = Settings.Load(Program.SettingsPath, out var problem);
            SettingsProblem = problem;
            Store = new SettingsStore(settings, Program.SettingsPath, OffsetList.BuiltIn);
            Library = new Library(Path.Combine(Program.DataFolder, "library.json"));
            Keeper = new Keeper(Store, Library, Http, Path.Combine(Program.DataFolder, "cache"), WindowsDrive.FindAll(includeVirtual: true));
            Drives = Keeper.Drives;
            Keeper.Changed += job => Dispatcher.BeginInvoke(() => Tell(job));
            Keeper.Start();
            // AutoPlay asks nothing of the discs CD Keeper is about to back up, window or not.
            autoPlay = AutoPlay.Listen(root => Settings.StartOnInsert && Drives.Any(d => Settings.Uses(d) && root.StartsWith(d.Letter, StringComparison.OrdinalIgnoreCase)));
            Program.ListenForOtherCopies(() => Dispatcher.BeginInvoke(() => ShowMainWindow()));
        }
        else
        {
            // The sample shows nothing of this PC's: a made-up music folder, too.
            Store = new SettingsStore(Sample.MadeUpSettings(), null);
            Library = Sample.Library();
            Drives = Sample.Drives();
            sampleJobs = Sample.Jobs(Drives, Library);
        }
        ShowTrayIcon();
        if (!Program.StartMinimized) ShowMainWindow();
    }

    // ---- The window and the tray ----------------------------------------------------------------------------------

    public void ShowMainWindow(string? page = null)
    {
        if (mainWindow is null)
        {
            mainWindow = new MainWindow();
            mainWindow.Closed += (_, _) => mainWindow = null;
            MainWindow = mainWindow;
        }
        if (page is not null) mainWindow.ShowPage(page);
        mainWindow.Show();
        if (mainWindow.WindowState == WindowState.Minimized) mainWindow.WindowState = WindowState.Normal;
        mainWindow.Activate();
    }

    /// <summary>The window is being closed: it's hidden, and CD Keeper goes on in the tray, which says so the first
    /// time; or, with that switched off (and in the sample), it's quitting, once the owner says so if discs are on their
    /// way.</summary>
    public WindowClosing Closing()
    {
        if (quitting) return WindowClosing.Close;
        if (!Settings.CloseToTray || Program.Sample)
        {
            if (!MayQuit()) return WindowClosing.Stay;
            quitting = true;
            Dispatcher.BeginInvoke(Quit);
            return WindowClosing.Close;
        }
        if (!Settings.ToldAboutTray)
        {
            Store.Update(s => s.ToldAboutTray = true);
            trayIcon?.ShowBalloonTip(6000, "Still backing up discs", "CD Keeper goes on in the tray: put a disc in and it's kept. Quit is in its icon's menu.", Forms.ToolTipIcon.Info);
        }
        return WindowClosing.Hide;
    }

    private void ShowTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open CD Keeper", null, (_, _) => ShowMainWindow());
        menu.Items.Add("Needs tags", null, (_, _) => ShowMainWindow("tags"));
        menu.Items.Add("Open the music folder", null, (_, _) =>
        {
            if (Directory.Exists(Settings.MusicFolder)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Settings.MusicFolder) { UseShellExecute = true })?.Dispose();
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit CD Keeper", null, (_, _) =>
        {
            if (MayQuit()) Quit();
        });
        using (var icon = GetResourceStream(new Uri("pack://application:,,,/cd-keeper;component/Assets/cd-keeper.ico")).Stream)
            trayIcon = new Forms.NotifyIcon
            {
                Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize),
                Text = "CD Keeper",
                ContextMenuStrip = menu,
                Visible = true,
            };
        trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left) ShowMainWindow();
        };
        trayIcon.BalloonTipClicked += (_, _) => ShowMainWindow(trayIcon.Tag as string);
        UpdateTrayText();
    }

    private void UpdateTrayText()
    {
        if (trayIcon is null) return;
        var jobs = Keeper?.Jobs ?? [];
        var reading = jobs.Count(j => j.Stage is Stage.Looking or Stage.Reading or Stage.Checking or Stage.ReadingAgain);
        var writing = jobs.Count(j => j.Stage is Stage.Waiting or Stage.Writing);
        var parts = new List<string>();
        if (reading > 0) parts.Add($"reading {reading}");
        if (writing > 0) parts.Add($"writing {writing}");
        var text = "CD Keeper: " + (parts.Count > 0 ? string.Join(", ", parts) : Settings.StartOnInsert ? "put a disc in" : "waiting");
        trayIcon.Text = text.Length > 127 ? text[..127] : text;
    }

    /// <summary>Tells, with a notice from the tray and a sound, when a disc is kept, or needs a hand: once a disc.</summary>
    private void Tell(DiscJob job)
    {
        UpdateTrayText();
        var (title, text, page, needsHand) = job.Stage switch
        {
            Stage.Done when job.Record is { Standing: DiscStanding.Kept } => ("Kept", Name(job), "kept", false),
            Stage.Done when job.Record is { Standing: DiscStanding.NeedsTags } => ("Kept, but it needs tags",
                $"music-id doesn't know {Name(job)} yet: it's in Needs tags, for you to pick or type what it is.", "tags", true),
            Stage.Done => ("Kept, but read it again", $"{Name(job)}: {job.Record?.Result ?? job.Message}", "tags", true),
            Stage.Failed => ("Not kept", $"{job.Drive.Letter} {Name(job)}: {job.Message}", "discs", true),
            Stage.NotAudio => ("Not an audio CD", $"The disc in {job.Drive.Letter} has no music on it, so it's left there.", "discs", true),
            _ => (null, null, null, false),
        };
        if (title is null || !told.Add(job)) return;
        if (job.Record is { ByHand: false } record && Settings.AskAlbum switch
            {
                AskAlbum.Always => true,
                AskAlbum.WhenUnsure => record.Choices != 1,
                _ => false,
            }) Ask(record);
        if (Settings.Sound) (needsHand ? SystemSounds.Exclamation : SystemSounds.Asterisk).Play();
        // The window in front shows it already.
        if (!Settings.Notify || trayIcon is null || mainWindow is { IsActive: true }) return;
        trayIcon.Tag = page;
        trayIcon.ShowBalloonTip(8000, title, text!.Length > 250 ? text[..250] : text, needsHand ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    /// <summary>Asks which album a disc was, once it's kept: one window at a time, the next disc's after it. Nothing waits
    /// for the answer.</summary>
    private void Ask(DiscRecord record)
    {
        toAsk.Enqueue(record.DiscId);
        if (asking is null) AskNext();
        else asking.Waiting(toAsk.Count);
    }

    private void AskNext()
    {
        asking = null;
        while (!quitting && toAsk.TryDequeue(out var discId))
        {
            // Answered meanwhile from the lists, or taken as the rest of its set, which it still may not be.
            if (Library?.Find(discId) is not { ByHand: false } record) continue;
            asking = PickWindow.Ask(record, active: mainWindow is { IsActive: true });
            asking.Waiting(toAsk.Count);
            asking.Closed += (_, _) => AskNext();
            return;
        }
    }

    private static string Name(DiscJob job) =>
        job.Title.Length == 0 ? "the disc" : job.Artist.Length > 0 && job.Artist != "Unknown artist" ? $"{job.Title}, by {job.Artist}" : job.Title;

    /// <summary>Whether to quit: with discs being read or written, only if the owner says so, as they'd be stopped.</summary>
    public bool MayQuit()
    {
        var busy = Keeper?.Jobs.Count(j => j.Stage is Stage.Reading or Stage.Checking or Stage.ReadingAgain or Stage.Waiting or Stage.Writing) ?? 0;
        if (busy == 0) return true;
        var question = busy == 1
            ? "A disc is being read or written. Quitting stops it, and it isn't kept: it can be put in again later."
            : $"{busy} discs are being read or written. Quitting stops them, and they aren't kept: they can be put in again later.";
        return MessageBox.Show(question + "\n\nQuit anyway?", "CD Keeper", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    public void Quit()
    {
        quitting = true;
        asking?.Close();
        mainWindow?.Close();
        if (trayIcon is not null) trayIcon.Visible = false;
        trayIcon?.Dispose();
        trayIcon = null;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        autoPlay?.Dispose();
        if (Keeper is { } keeper)
        {
            keeper.Dispose();
            foreach (var drive in keeper.Drives) drive.Dispose();
        }
        trayIcon?.Dispose();
        base.OnExit(e);
    }
}
