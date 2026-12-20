using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.App;

/// <summary>A drive on the Discs page, and what's in it: it changes as discs go in and out.</summary>
public sealed class DriveRow(ICdDrive drive) : INotifyPropertyChanged
{
    public ICdDrive Drive { get; } = drive;
    public string Letter => Drive.Letter;
    public string Name => Drive.IsVirtual ? $"{Drive.Name} (virtual)" : Drive.Name;

    public string Status { get => status; set => Set(ref status, value); }
    public string Detail { get => detail; set => Set(ref detail, value); }
    public string Codes { get => codes; set => Set(ref codes, value); }

    private string status = "Looking…", detail = "", codes = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set(ref string field, string value, [CallerMemberName] string? name = null)
    {
        if (field == value) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>Shows what's in the drive.</summary>
    public void Show(DiscInfo? disc, string? problem = null)
    {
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
            Detail = "Waiting for a disc.";
            Codes = "";
            return;
        }
        var tracks = disc.Layout.AudioTracks.Count();
        var data = disc.Layout.Tracks.Count - tracks;
        Status = disc.CdText is { Album: { } album } text ? (text.AlbumArtist is { } artist ? $"{album}, by {artist}" : album) : "An audio CD";
        Detail = $"{tracks} tracks, {disc.Seconds / 60}:{disc.Seconds % 60:00}" + (data > 0 ? $", and {data} data track{(data == 1 ? "" : "s")}" : "")
            + (disc.CdText is null ? ". No CD-Text." : ". CD-Text from the disc.");
        Codes = $"Disc ID {disc.DiscId} · freedb {disc.FreedbId}" + (disc.Catalog is { } barcode ? $" · barcode {barcode}" : "")
            + (disc.Isrcs.Count > 0 ? $" · ISRCs for {disc.Isrcs.Count} of {tracks} tracks" : "");
    }
}

/// <summary>
/// The PC's CD drives and what's in each, kept up to date as discs go in and out. Each drive is read on a thread of its
/// own, so one slow to spin up never holds up another. Backing up comes with each drive's line.
/// </summary>
public sealed partial class DiscsPage : UserControl
{
    private readonly List<DriveRow> rows = [];

    public DiscsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (rows.Count == 0) Find(); };
        Dispatcher.ShutdownStarted += (_, _) => Close();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        Close();
        Find();
    }

    private void Find()
    {
        var problems = new List<string>();
        IEnumerable<ICdDrive> drives = Program.Sample ? SampleDrives() : WindowsDrive.FindAll(App.Settings.IncludeVirtualDrives, problems);
        foreach (var drive in drives)
        {
            var row = new DriveRow(drive);
            rows.Add(row);
            drive.MediaChanged += (_, _) => Look(row);
            Look(row);
        }
        Drives.ItemsSource = null;
        Drives.ItemsSource = rows;
        Summary.Text = rows.Count switch
        {
            0 => "No CD drive was found. Plug one in and look again.",
            1 => "One drive.",
            _ => $"{rows.Count} drives, each with its own disc.",
        } + (problems.Count > 0 ? " " + string.Join(" ", problems) : "");
    }

    /// <summary>Reads what's in a drive, away from the window, and shows it.</summary>
    private void Look(DriveRow row)
    {
        Dispatcher.BeginInvoke(() => { row.Status = "Looking…"; row.Detail = ""; row.Codes = ""; });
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
            Dispatcher.BeginInvoke(() => row.Show(disc, problem));
        });
    }

    private void Close()
    {
        foreach (var row in rows) row.Drive.Dispose();
        rows.Clear();
    }

    /// <summary>Made-up drives and a made-up disc, for the README's pictures.</summary>
    private static List<ICdDrive> SampleDrives()
    {
        var lengths = new[] { 214.4, 187.2, 243.9, 201.5, 176.3, 228.8, 195.0, 263.1, 182.7, 219.6, 240.2, 305.4 };
        var titles = new Dictionary<int, string> { [0] = "First Album" };
        for (var i = 1; i <= lengths.Length; i++) titles[i] = $"Song {i}";
        var layout = FakeDisc.OfLengths(lengths).Layout;
        var disc = new FakeDisc(layout)
        {
            CdTextPacks = CdText.Write(titles, new Dictionary<int, string> { [0] = "Ada Band" }, lengths.Length),
            Catalog = "0123456789012",
        };
        var withDisc = new FakeDrive("F:");
        withDisc.Insert(disc);
        return [withDisc, new FakeDrive("G:")];
    }
}
