using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Flac;
using Strongthium.CdKeeper.Line;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.App;

/// <summary>A disc of a release that could be the disc in hand, as the picking window lists it.</summary>
public sealed class ChoiceRow(ReleaseChoice choice, MediumChoice medium, double distance)
{
    public ReleaseChoice Choice { get; } = choice;
    public MediumChoice Medium { get; } = medium;
    public double Distance { get; } = distance;

    public string Glyph => Choice.By is "discid" ? "\uE73E" : "\uE93C";
    public string Title => Choice.Title + (Medium.Count > 1 ? $", disc {Medium.Position} of {Medium.Count}" + (Medium.Title is { } t ? $": {t}" : "") : "");
    public string Artist => Choice.Artist.Length > 0 ? $"  by {Choice.Artist}" : "";

    public string Release => string.Join(" · ", new[]
    {
        Choice.Date, Choice.Country,
        string.Join(" ", new[] { Choice.Label, Choice.Catalog }.Where(p => p is not null)) is { Length: > 0 } label ? label : null,
        Choice.Barcode is { } barcode ? $"barcode {barcode}" : null,
        Medium.Format,
        Choice.Status is { } status and not "official" ? status : null,
    }.Where(p => p is { Length: > 0 }));

    public string Fit
    {
        get
        {
            var how = Choice.By switch
            {
                "discid" => "This disc's own ID is on it in MusicBrainz",
                "toc" => "Its tracks are as long as this disc's",
                "mbid" => "The release asked for",
                _ => "Found by its name",
            };
            var lengths = Medium.Lengths.All(l => l is null) ? "MusicBrainz has no lengths for its tracks"
                : Distance < 0.05 ? "every track the same length"
                : Distance <= 3 ? $"its tracks within {Distance.ToString("0.0", CultureInfo.CurrentCulture)} s of this disc's, on average"
                : $"its tracks {Distance.ToString("0", CultureInfo.CurrentCulture)} s off this disc's, on average: another version, likely";
            return $"{how}; {Medium.Lengths.Count} tracks, {lengths}.";
        }
    }
}

/// <summary>A track of the details typed by hand.</summary>
public sealed class TypedTrack
{
    public int Number { get; init; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
}

/// <summary>
/// Picking what a kept disc is, for a disc music-id didn't know, or to change the pressing it was tagged as: from the
/// releases music-id has for the disc, or finds by name or by a MusicBrainz address; or typed in. Only a release's discs
/// with as many tracks as this one are offered, closest in length first. The files are then tagged again, without the
/// disc.
/// </summary>
public sealed partial class PickWindow : Window
{
    private readonly DiscRecord record;
    private readonly DiscLayout layout;
    private readonly ObservableCollection<TypedTrack> typed = [];
    private CancellationTokenSource? asking;

    private PickWindow(DiscRecord record)
    {
        InitializeComponent();
        Icon = App.Icon;
        this.record = record;
        layout = record.Layout;
        var tracks = layout.AudioTracks.Count();
        var seconds = (layout.AudioEnd - layout.Tracks[0].Start) / Cd.SectorsPerSecond;
        var known = !record.Title.StartsWith("Unknown album", StringComparison.Ordinal);
        DiscText.Text = $"{tracks} tracks, {seconds / 60}:{seconds % 60:00}, kept {record.When.ToLocalTime():d MMMM} as "
            + (known ? $"{record.Title}" + (record.Artist is { Length: > 0 } a && a != "Unknown artist" ? $", by {a}" : "") : "an unknown album")
            + (record.ByHand ? ", tagged by hand." : ".");
        if (record.Artist != "Unknown artist") ArtistBox.Text = record.Artist;
        if (known) AlbumBox.Text = record.Title;

        TypedAlbum.Text = known ? record.Title : "";
        TypedArtist.Text = record.Artist == "Unknown artist" ? "" : record.Artist;
        TypedDisc.Text = record.DiscNumber.ToString(CultureInfo.CurrentCulture);
        TypedDiscs.Text = record.DiscTotal.ToString(CultureInfo.CurrentCulture);
        foreach (var track in layout.AudioTracks) typed.Add(new TypedTrack { Number = track.Number });
        TypedTracks.ItemsSource = typed;
        Loaded += async (_, _) =>
        {
            FillTyped();
            await AskAsync(withDisc: true);
        };
        Closed += (_, _) => asking?.Cancel();
    }

    /// <summary>Opens the window for a kept disc; true when it was tagged again.</summary>
    public static bool Open(Window owner, DiscRecord record) => new PickWindow(record) { Owner = owner }.ShowDialog() == true;

    /// <summary>The typed details start as the files' own tags.</summary>
    private void FillTyped()
    {
        try
        {
            for (var i = 0; i < typed.Count && i < record.Files.Count; i++)
            {
                if (!File.Exists(record.Files[i])) return;
                var tags = FlacDecoder.ReadTags(record.Files[i]);
                string? Tag(string name) => tags.FirstOrDefault(t => t.Name == name).Value;
                if (Tag("TITLE") is { } title && !title.StartsWith("Track ", StringComparison.Ordinal)) typed[i].Title = title;
                if (Tag("ARTIST") is { } artist && artist != (Tag("ALBUMARTIST") ?? record.Artist) && artist != "Unknown artist") typed[i].Artist = artist;
                if (i == 0 && Tag("DATE") is { Length: >= 4 } date) TypedYear.Text = date[..4];
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Unreadable tags: the details start blank.
        }
        TypedTracks.Items.Refresh();
    }

    private void How_Checked(object sender, RoutedEventArgs e)
    {
        if (FindPanel is null) return;
        var find = FindTab.IsChecked == true;
        FindPanel.Visibility = find ? Visibility.Visible : Visibility.Collapsed;
        TypePanel.Visibility = find ? Visibility.Collapsed : Visibility.Visible;
        TagButton.Content = find ? "Tag the disc as this album" : "Tag the disc with these details";
        StatusText.Text = "";
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await AskAsync(withDisc: false);

    private async void Box_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await AskAsync(withDisc: false);
    }

    private void Choices_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Choices.SelectedItem is ChoiceRow) Tag_Click(sender, e);
    }

    /// <summary>Asks music-id: for the disc's own releases first (by its ID, or its tracks' lengths), then by what's in
    /// the boxes.</summary>
    private async Task AskAsync(bool withDisc)
    {
        if (App.MusicId() is not { } client)
        {
            FoundText.Text = "Put your music-id server's address in Settings first: it's what's searched.";
            return;
        }
        asking?.Cancel();
        var cancel = (asking = new CancellationTokenSource()).Token;
        var album = AlbumBox.Text.Trim();
        if (!withDisc && album.Length == 0)
        {
            FoundText.Text = "Type the album's name, and its artist if you know it.";
            return;
        }
        FoundText.Text = "Asking music-id…";
        SearchButton.IsEnabled = false;
        var found = new List<ReleaseChoice>();
        string? problem = null;
        try
        {
            if (withDisc)
            {
                try
                {
                    found.AddRange(await client.DiscChoicesAsync(record.Disc.MusicBrainzToc, cancel));
                }
                catch (MusicIdException exception) when (exception.Message.Contains("older than its disc lookups", StringComparison.Ordinal))
                {
                    // An older music-id: its search still answers.
                }
            }
            if (ReleaseChoice.MbidIn(album) is { } mbid)
            {
                if (await client.ReleaseAsync(mbid, cancel) is { } release) found.Insert(0, release);
                else problem = $"music-id has no release {mbid}.";
            }
            else if (album.Length > 0) found.AddRange(await client.SearchAlbumAsync(ArtistBox.Text.Trim(), album, cancel));
        }
        catch (MusicIdException exception)
        {
            problem = exception.Message;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            SearchButton.IsEnabled = true;
        }
        ShowFound(found, problem);
    }

    private void ShowFound(List<ReleaseChoice> found, string? problem)
    {
        var rows = new List<ChoiceRow>();
        var seen = new HashSet<string>();
        var others = 0;
        foreach (var choice in found)
        {
            if (!seen.Add(choice.Mbid)) continue;
            var fits = 0;
            foreach (var medium in choice.Media)
                if (ReleaseChoice.Distance(medium, layout) is { } distance)
                {
                    rows.Add(new ChoiceRow(choice, medium, distance));
                    fits++;
                }
            if (fits == 0) others++;
        }
        // The disc's own first, as music-id has them; then the closest in length.
        rows = [.. rows.OrderBy(r => r.Choice.By is "discid" or "toc" or "mbid" ? 0 : 1)
            .ThenBy(r => r.Choice.By is "discid" or "toc" or "mbid" ? 0 : Math.Round(r.Distance)).ThenByDescending(r => r.Choice.Score)];
        Choices.ItemsSource = rows;
        Choices.SelectedItem = rows.FirstOrDefault(r => r.Choice.Mbid == record.ReleaseMbid && r.Medium.Position == record.DiscNumber) ?? rows.FirstOrDefault();
        if (Choices.SelectedItem is { } selected) Choices.ScrollIntoView(selected);
        var tracks = layout.AudioTracks.Count();
        FoundText.Text = problem ?? (rows.Count, others) switch
        {
            (0, 0) => "music-id found nothing by that name. Try fewer words, or type the details instead.",
            (0, _) => $"music-id found {others} release{(others == 1 ? "" : "s")}, but none with a disc of {tracks} tracks, as this one has.",
            (_, 0) => $"{rows.Count} that could be this disc.",
            _ => $"{rows.Count} that could be this disc, and {others} release{(others == 1 ? "" : "s")} left out: no disc of {tracks} tracks.",
        };
    }

    private async void Tag_Click(object sender, RoutedEventArgs e)
    {
        AlbumTags? album;
        if (FindTab.IsChecked == true)
        {
            if (Choices.SelectedItem is not ChoiceRow row)
            {
                StatusText.Text = "Pick the album first.";
                return;
            }
            album = row.Choice.Tags(row.Medium.Position, record.DiscId);
            if (album is null)
            {
                StatusText.Text = "music-id's answer hasn't that disc's tracks.";
                return;
            }
        }
        else
        {
            TypedTracks.CommitEdit();
            TypedTracks.CommitEdit();
            if (TypedAlbum.Text.Trim().Length == 0)
            {
                StatusText.Text = "Type the album's name first.";
                return;
            }
            var disc = int.TryParse(TypedDisc.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var d) && d is >= 1 and <= 99 ? d : 1;
            var discs = int.TryParse(TypedDiscs.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var n) && n is >= 1 and <= 99 ? n : 1;
            album = ReleaseTags.Typed(record.Disc, TypedAlbum.Text, TypedArtist.Text, TypedYear.Text,
                [.. typed.Select(t => (t.Title, (string?)t.Artist))], disc, Math.Max(disc, discs));
        }

        if (App.Keeper is not { } keeper)
        {
            StatusText.Text = "This is the sample: nothing is tagged.";
            return;
        }
        TagButton.IsEnabled = false;
        StatusText.Text = "Tagging the files…";
        try
        {
            await keeper.RetagAsync(record, album);
            DialogResult = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            StatusText.Text = $"Not tagged: {exception.Message}";
            TagButton.IsEnabled = true;
        }
    }
}
