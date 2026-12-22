using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Line;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.App;

/// <summary>A drive on the Discs page, and what's in it: it changes as discs go in and out, and through the line.</summary>
public sealed class DriveRow(ICdDrive drive) : INotifyPropertyChanged
{
    public ICdDrive Drive { get; } = drive;
    public string Letter => Drive.Letter;
    public string Name => Drive.IsVirtual ? $"{Drive.Name} (virtual)" : Drive.Name;

    public string Status { get => status; set => Set(ref status, value); }
    public string Detail { get => detail; set => Set(ref detail, value); }
    public string Codes { get => codes; set => Set(ref codes, value); }
    /// <summary>How learning the drive's read offset is going; blank once it's known.</summary>
    public string Calibration { get => calibration; set => Set(ref calibration, value); }
    public Visibility CalibrationShown { get => calibrationShown; set => Set(ref calibrationShown, value); }
    /// <summary>How far the disc's read has got, from 0 to 100; shown while there's a read.</summary>
    public double Progress { get => progress; set => Set(ref progress, value); }
    public Visibility ProgressShown { get => progressShown; set => Set(ref progressShown, value); }
    public Visibility StartShown { get => startShown; set => Set(ref startShown, value); }

    /// <summary>The disc's tracks, with what music-id expects of each.</summary>
    public IReadOnlyList<TrackRow> Tracks { get => tracks; private set { Set(ref tracks, value); Changed(nameof(TracksShown)); } }
    public Visibility TracksShown => tracks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>The cover of the album the disc most likely is.</summary>
    public CoverSource? Cover { get => cover; private set { Set(ref cover, value); Changed(nameof(CoverShown)); Changed(nameof(GlyphShown)); } }
    public Visibility CoverShown => tracks.Count > 0 || cover is not null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility GlyphShown => CoverShown == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>When, where and by whom the album came out.</summary>
    public string Published { get => published; private set { Set(ref published, value); Changed(nameof(PublishedShown)); } }
    public Visibility PublishedShown => published.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    private IReadOnlyList<TrackRow> tracks = [];
    private CoverSource? cover;
    private string published = "";
    private (DiscInfo? Disc, AlbumTags? Album) listed;

    /// <summary>Lists a disc's tracks, once for each disc and what's known of it: its progress comes many times a second.</summary>
    private void List(DiscInfo? disc, AlbumTags? album)
    {
        if (ReferenceEquals(listed.Disc, disc) && ReferenceEquals(listed.Album, album)) return;
        listed = (disc, album);
        Tracks = disc is null ? [] : TrackRow.Of(disc.Layout, album);
        Cover = Covers.Of(album);
        Published = album?.Identified == true ? album.Published : "";
    }

    /// <summary>Shows the album a disc was kept as before, without its tracks: it isn't read again.</summary>
    private void List(DiscRecord? kept)
    {
        listed = default;
        Tracks = [];
        Cover = kept is null ? null : Covers.Of(kept);
        Published = kept?.Published ?? "";
    }

    /// <summary>Whether CD Keeper uses the drive: switched off, it's left alone, not watched, read or ejected.</summary>
    public bool Use
    {
        get => use;
        set
        {
            if (use == value) return;
            use = value;
            Changed(nameof(Use));
            UseChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? UseChanged;

    private string status = "Looking…", detail = "", codes = "", calibration = "";
    private double progress;
    private Visibility progressShown = Visibility.Collapsed, startShown = Visibility.Collapsed, calibrationShown = Visibility.Collapsed;
    private bool use;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed(name!);
    }

    /// <summary>Set without saying so: when the row is first made, and when the switch is changed in Settings.</summary>
    public void StartAs(bool used)
    {
        use = used;
        Changed(nameof(Use));
    }

    /// <summary>Says that the drive's read offset is still being learned, while it is.</summary>
    public void ShowCalibration()
    {
        var offset = App.Store.Offset(Drive);
        var learning = Use && !Drive.IsVirtual && !offset.Known;
        Calibration = learning ? $"This drive's read offset isn't known yet. {DriveSetting.Learning(offset)}" : "";
        CalibrationShown = learning ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowOff()
    {
        Status = "Not used";
        Detail = "Switched off: CD Keeper leaves this drive alone. Switch it on to back up the discs put in it.";
        Codes = "";
        List(null, null);
        ProgressShown = StartShown = Visibility.Collapsed;
    }

    /// <summary>Shows what's in the drive, when the line isn't at it.</summary>
    public void Show(DiscInfo? disc, string? problem, bool canStart)
    {
        ProgressShown = Visibility.Collapsed;
        StartShown = disc is not null && canStart ? Visibility.Visible : Visibility.Collapsed;
        List(problem is null ? disc : null, problem is null && disc is not null ? ReleaseTags.Unknown(disc) : null);
        if (problem is not null)
        {
            Status = "Couldn't read the disc";
            Detail = problem;
            Codes = "";
            return;
        }
        if (disc is null)
        {
            Status = "No disc";
            Detail = App.Settings.StartOnInsert ? "Put a CD in: it's backed up, then ejected." : "Waiting for a disc.";
            Codes = "";
            return;
        }
        var tracks = disc.Layout.AudioTracks.Count();
        Status = disc.CdText is { Album: { } album } text ? (text.AlbumArtist is { } artist ? $"{album}, by {artist}" : album) : "An audio CD";
        Detail = $"{tracks} tracks, {disc.Seconds / 60}:{disc.Seconds % 60:00}" + (disc.CdText is null ? "." : ". CD-Text from the disc.");
        Codes = $"Disc ID {disc.DiscId}";
    }

    /// <summary>Shows a disc on its way through the line.</summary>
    public void Show(DiscJob job)
    {
        var name = job.Title.Length > 0 ? (job.Artist.Length > 0 ? $"{job.Title}, by {job.Artist}" : job.Title) : "An audio CD";
        Status = job.Stage switch
        {
            Stage.Looking => "Looking at the disc…",
            Stage.Reading => $"Reading {name}" + (job.Speed > 0 ? $", at {job.Speed:0.0}x" : ""),
            Stage.Checking => $"Checking {name} against CTDB",
            Stage.ReadingAgain => $"Reading {name} again, to compare",
            Stage.Waiting or Stage.Writing => $"{name}: read, and ejected",
            Stage.Done => $"Kept: {name}",
            Stage.AlreadyKept => $"Already kept: {name}",
            Stage.NotAudio => "Not an audio CD",
            _ => $"Not kept: {name}",
        };
        Detail = job.Stage switch
        {
            Stage.Waiting or Stage.Writing => "Being written. Put the next disc in.",
            Stage.Reading or Stage.ReadingAgain => job.HowFar,
            _ => job.Message,
        };
        Codes = job.Disc is { } disc ? $"Disc ID {disc.DiscId}" : "";
        ProgressShown = job.Stage is Stage.Reading or Stage.ReadingAgain && job.Done is not null ? Visibility.Visible : Visibility.Collapsed;
        Progress = (job.Done ?? 0) * 100;
        StartShown = Visibility.Collapsed;
        if (job.Stage == Stage.AlreadyKept) List(job.Disc is { } known ? App.Library?.Find(known.DiscId) : null);
        else List(job.Stage == Stage.NotAudio ? null : job.Disc, job.Expected);
        if (job.Disc?.Layout is { } layout)
            foreach (var track in tracks) track.Show(job, layout.Tracks[0].Start, layout.AudioEnd);
    }
}

/// <summary>
/// The PC's CD drives and what's in each, as discs go in and out and through the line: each drive reads its own disc,
/// at the same time as the others.
/// </summary>
public sealed partial class DiscsPage : UserControl
{
    private readonly List<DriveRow> rows = [];
    private readonly Dictionary<ICdDrive, EventHandler> watching = [];

    public DiscsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (rows.Count == 0) Find(); };
        if (App.Keeper is { } keeper) keeper.Changed += job => Dispatcher.BeginInvoke(() => Show(job));
        // A drive switched on or off in Settings.
        App.Store.Changed += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            foreach (var row in rows.Where(r => r.Use != App.Settings.Uses(r.Drive)))
            {
                row.StartAs(App.Settings.Uses(row.Drive));
                Watch(row);
            }
            foreach (var row in rows) row.ShowCalibration();
            ShowSummary();
        });
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in rows) Look(row);
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DriveRow row } && App.Keeper is { } keeper) keeper.Begin(row.Drive);
    }

    private void Find()
    {
        foreach (var drive in App.Drives)
        {
            var row = new DriveRow(drive);
            row.StartAs(App.Settings.Uses(drive));
            row.ShowCalibration();
            rows.Add(row);
            row.UseChanged += (_, _) =>
            {
                App.Store.Update(s => s.Use(drive, row.Use));
                App.Keeper?.Watch(drive);
                Watch(row);
                ShowSummary();
            };
            Watch(row);
        }
        Drives.ItemsSource = rows;
        ShowSummary();
    }

    /// <summary>Shows what's in a drive that's on as discs go in and out; the line does the rest.</summary>
    private void Watch(DriveRow row)
    {
        if (watching.Remove(row.Drive, out var old)) row.Drive.MediaChanged -= old;
        if (!row.Use)
        {
            row.ShowOff();
            return;
        }
        EventHandler changed = (_, _) =>
        {
            // With "start as soon as a disc is put in", the line is at it already: its changes say what's going on.
            if (!App.Settings.StartOnInsert || App.Keeper is null) Look(row);
        };
        watching[row.Drive] = changed;
        row.Drive.MediaChanged += changed;
        Look(row);
    }

    private void Show(DiscJob job)
    {
        if (rows.FirstOrDefault(r => r.Drive == job.Drive) is not { Use: true } row) return;
        // A job that has just gone (the disc taken out) leaves the drive to say what's in it.
        if (App.Keeper is { } keeper && !keeper.Jobs.Contains(job)) Look(row);
        else row.Show(job);
    }

    private void ShowSummary()
    {
        var used = rows.Count(r => r.Use);
        Summary.Text = (rows.Count, used) switch
        {
            (0, _) => "No CD drive was found. Plug one in and start CD Keeper again.",
            (1, 1) => "One drive.",
            (1, 0) => "One drive, switched off.",
            (_, 0) => $"{rows.Count} drives, all switched off.",
            _ when used == rows.Count => $"{rows.Count} drives, each backing up its own disc.",
            _ => $"{rows.Count} drives, {used} of them used, each backing up its own disc.",
        };
    }

    /// <summary>Reads what's in a drive, away from the window, and shows it.</summary>
    private void Look(DriveRow row)
    {
        Task.Run(() =>
        {
            DiscInfo? disc = null;
            string? problem = null;
            try
            {
                disc = DiscReading.Read(row.Drive);
            }
            catch (IOException exception)
            {
                problem = exception.Message;
            }
            Dispatcher.BeginInvoke(() =>
            {
                var job = App.Jobs.FirstOrDefault(j => j.Drive == row.Drive && j.Stage is not (Stage.Done or Stage.AlreadyKept or Stage.Failed or Stage.NotAudio));
                if (job is not null) row.Show(job);
                else row.Show(disc, problem, canStart: App.Keeper is not null);
            });
        });
    }
}
