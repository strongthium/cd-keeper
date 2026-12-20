using System.Windows;
using System.Windows.Controls;
using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.App;

/// <summary>A drive on the Discs page.</summary>
public sealed record DriveRow(string Letter, string Name, string Status, string Detail);

/// <summary>
/// The PC's CD drives and what's in them. For now it lists them and whether a disc is in each; reading, checking and
/// ejecting come with each drive's line.
/// </summary>
public sealed partial class DiscsPage : UserControl
{
    public DiscsPage()
    {
        InitializeComponent();
        Show();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Show();

    private void Show()
    {
        var rows = Program.Sample ? SampleRows() : PcRows();
        Drives.ItemsSource = rows;
        Summary.Text = rows.Count switch
        {
            0 => "No CD drive was found. Plug one in and look again.",
            1 => "One drive.",
            _ => $"{rows.Count} drives.",
        };
    }

    /// <summary>The PC's own drives, as Windows lists them.</summary>
    private static List<DriveRow> PcRows()
    {
        var rows = new List<DriveRow>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.CDRom) continue;
            var letter = drive.Name.TrimEnd('\\');
            bool ready;
            string label = "";
            try
            {
                ready = drive.IsReady;
                if (ready) label = drive.VolumeLabel;
            }
            catch (IOException)
            {
                ready = false;
            }
            rows.Add(new DriveRow(letter, "CD drive", ready ? "A disc is in it" : "No disc", ready && label.Length > 0 ? label : "Waiting for a disc."));
        }
        return rows;
    }

    /// <summary>Made-up drives and a made-up disc, for the README's pictures.</summary>
    private static List<DriveRow> SampleRows()
    {
        var disc = FakeDisc.OfLengths(214.4, 187.2, 243.9, 201.5, 176.3, 228.8, 195.0, 263.1, 182.7, 219.6, 240.2, 305.4);
        var seconds = disc.Layout.LeadOut / Cd.SectorsPerSecond;
        return
        [
            new DriveRow("F:", "Strongthium Test Drive", "A disc is in it", $"{disc.Layout.Tracks.Count} tracks, {seconds / 60}:{seconds % 60:00}"),
            new DriveRow("G:", "Strongthium Test Drive", "No disc", "Waiting for a disc."),
        ];
    }
}
