using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Files;
using Strongthium.CdKeeper.Flac;
using Strongthium.CdKeeper.Line;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.App;

/// <summary>A disc of a release that could be the disc in hand, as the picking window lists it.</summary>
public sealed class ChoiceRow(ReleaseChoice choice, MediumChoice medium, double distance, AlbumTags album)
{
    public ReleaseChoice Choice { get; } = choice;
    public MediumChoice Medium { get; } = medium;
    public double Distance { get; } = distance;
    public AlbumTags Album { get; } = album;
    public CoverSource? Cover { get; } = Covers.Of(album);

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

/// <summary>A track of the details typed by hand, beside what the disc says of it.</summary>
public sealed class TypedTrack : INotifyPropertyChanged
{
    private string title = "", artist = "";

    public int Number { get; init; }
    /// <summary>Where it starts on the disc.</summary>
    public string Start { get; init; } = "";
    public string Length { get; init; } = "";
    public string TitleName => $"Song {Number}";
    public string ArtistName => $"Song {Number}'s artist";

    public string Title
    {
        get => title;
        set
        {
            title = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
        }
    }

    public string Artist
    {
        get => artist;
        set
        {
            artist = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Artist)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>A cover found for an album typed by hand: another release's, whatever its tracks.</summary>
public sealed record CoverRow(AlbumTags Album, CoverSource Cover)
{
    public string Title => Album.Title;
    public string Artist => Album.Artist;
    public string Tip => string.Join("\n", new[] { Album.Title, Album.Artist, Album.Published }.Where(t => t.Length > 0));
}

/// <summary>
/// Picking what a kept disc is, once it's done, or later from the lists: from the releases music-id has for the disc,
/// or finds by name or by a MusicBrainz address; or Manual, with the songs typed in and a cover searched for on its own.
/// Only a release's discs with as many tracks as this one are offered, closest in length first. The files are then
/// tagged again, without the disc.
/// </summary>
public sealed partial class PickWindow : Window
{
    private DiscRecord record;
    private readonly DiscLayout layout;
    private readonly bool afterRead;
    private readonly ObservableCollection<TypedTrack> typed = [];
    private CancellationTokenSource? asking, coverAsking;
    private Cover? ownCover;
    private AlbumTags? coverFrom;
    private bool noCover;
    /// <summary>The release that what's typed is put over, when it's that album but for its cover or a name.</summary>
    private AlbumTags? basis;

    private PickWindow(DiscRecord record, bool afterRead)
    {
        InitializeComponent();
        Icon = App.Icon;
        this.record = record;
        this.afterRead = afterRead;
        layout = record.Layout;
        var tracks = layout.AudioTracks.Count();
        var known = !record.Title.StartsWith("Unknown album", StringComparison.Ordinal);
        DiscText.Text = $"{tracks} tracks, {Times.Text((layout.AudioEnd - layout.Tracks[0].Start) / (double)Cd.SectorsPerSecond)}, kept "
            + (afterRead ? $"at {record.When.ToLocalTime():HH:mm}" : $"{record.When.ToLocalTime():d MMMM}") + " as "
            + (known ? $"{record.Title}" + (record.DiscTotal > 1 ? $", disc {record.DiscNumber} of {record.DiscTotal}" : "") + (record.Artist is { Length: > 0 } a && a != "Unknown artist" ? $", by {a}" : "") : "an unknown album")
            + (record.ByHand ? ", tagged by hand." : ".");
        if (known) SearchBox.Text = record.Title + (record.Artist != "Unknown artist" ? " - " + record.Artist : "");
        LaterButton.Content = afterRead ? "Later" : "Cancel";
        if (afterRead)
        {
            ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            AutoPlay.Quiet(this);
        }

        TypedAlbum.Text = known ? record.Title : "";
        TypedArtist.Text = record.Artist == "Unknown artist" ? "" : record.Artist;
        CoverSearchBox.Text = known ? SearchBox.Text : "";
        TypedDisc.Text = record.DiscNumber.ToString(CultureInfo.CurrentCulture);
        TypedDiscs.Text = record.DiscTotal.ToString(CultureInfo.CurrentCulture);
        foreach (var track in TrackRow.Of(layout, null)) typed.Add(new TypedTrack { Number = track.Number, Start = track.Start, Length = track.Length });
        TypedTracks.ItemsSource = typed;
        ShowCover(Covers.Of(record), Covers.Of(record) is null ? "None yet." : "The one it has.");
        Loaded += async (_, _) =>
        {
            FillTyped();
            await AskAsync(withDisc: true);
            // Nothing to pick from: Manual it is, unless something has been typed to search for meanwhile.
            if (Choices.Items.Count == 0 && App.MusicId() is not null && FindTab.IsChecked == true && !SearchBox.IsKeyboardFocused) TypeTab.IsChecked = true;
        };
        Closed += (_, _) =>
        {
            asking?.Cancel();
            coverAsking?.Cancel();
        };
    }

    /// <summary>Opens the window for a kept disc; true when it was tagged again.</summary>
    public static bool Open(Window owner, DiscRecord record) => new PickWindow(record, afterRead: false) { Owner = owner }.ShowDialog() == true;

    /// <summary>Asks which album a disc just read is, in a window that holds nothing up: the drives go on, and the disc is
    /// kept as it is until it's answered. It doesn't take the keyboard from another program.</summary>
    public static PickWindow Ask(DiscRecord record, bool active)
    {
        var window = new PickWindow(record, afterRead: true) { ShowActivated = active };
        window.Show();
        return window;
    }

    /// <summary>How many more discs are waiting to be asked about, said beside the buttons.</summary>
    public void Waiting(int discs)
    {
        if (discs > 0) StatusText.Text = discs == 1 ? "One more disc after this one." : $"{discs} more discs after this one.";
    }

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
                if (Tag("TITLE") is { } title && title != $"Track {typed[i].Number}") typed[i].Title = title;
                if (Tag("ARTIST") is { } artist && artist != (Tag("ALBUMARTIST") ?? record.Artist) && artist != "Unknown artist") typed[i].Artist = artist;
                if (i == 0 && Tag("DATE") is { Length: >= 4 } date) TypedYear.Text = date[..4];
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Unreadable tags: the details start blank.
        }
    }

    private void How_Checked(object sender, RoutedEventArgs e)
    {
        if (FindPanel is null) return;
        var find = FindTab.IsChecked == true;
        FindPanel.Visibility = find ? Visibility.Visible : Visibility.Collapsed;
        TypePanel.Visibility = find ? Visibility.Collapsed : Visibility.Visible;
        NoneButton.Visibility = find ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = "";
        ShowButton();
    }

    private bool IsWhatItIs(ChoiceRow row) => row.Choice.Mbid == record.ReleaseMbid && row.Medium.Position == record.DiscNumber;

    private void ShowButton() =>
        TagButton.Content = FindTab.IsChecked != true ? "Tag it with these details" : Choices.SelectedItem is ChoiceRow row && IsWhatItIs(row) ? "Yes, that's it" : "Tag it as this album";

    private void None_Click(object sender, RoutedEventArgs e)
    {
        if (basis is not null) TypedHint.Text = Hint;
        basis = null;
        TypeTab.IsChecked = true;
    }

    private const string Hint = "Where each song starts and how long it is come from the disc. Enter goes to the next one. An artist only where it isn't the album's.";

    /// <summary>The album picked, with another cover: Manual, filled in with it.</summary>
    private void OtherCover_Click(object sender, RoutedEventArgs e)
    {
        if (Choices.SelectedItem is not ChoiceRow { Album: var album } row) return;
        basis = album;
        TypedAlbum.Text = album.Title;
        TypedArtist.Text = album.Artist;
        TypedYear.Text = album.Year ?? "";
        TypedDisc.Text = album.DiscNumber.ToString(CultureInfo.CurrentCulture);
        TypedDiscs.Text = album.DiscTotal.ToString(CultureInfo.CurrentCulture);
        foreach (var track in typed)
        {
            var tags = album.Tracks.FirstOrDefault(t => t.Number == track.Number);
            track.Title = tags?.Title ?? "";
            track.Artist = tags is null || tags.Artist == album.Artist ? "" : tags.Artist;
        }
        (ownCover, coverFrom, noCover) = (null, null, false);
        CoverChoices.SelectedItem = null;
        ShowCover(row.Cover, row.Cover is null ? "None published." : "The album's own.");
        CoverSearchBox.Text = $"{album.Title} - {album.Artist}".TrimEnd(' ', '-');
        TypedHint.Text = "Filled in from the album you picked: everything else published of it is kept. Search for a cover on the right.";
        TypeTab.IsChecked = true;
        CoverSearchBox.Focus();
    }

    private void Later_Click(object sender, RoutedEventArgs e) => Close();

    // ---- Pick the album ----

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

    private void Choices_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ShowButton();
        PickedPanel.Visibility = Choices.SelectedItem is ChoiceRow ? Visibility.Visible : Visibility.Hidden;
        if (Choices.SelectedItem is not ChoiceRow { Album: var album } row) return;
        PickedCover.Cover = row.Cover;
        PickedTitle.Text = row.Title;
        PickedArtist.Text = album.Artist;
        PickedTracks.ItemsSource = TrackRow.Of(layout, album);
        PickedDetails.ItemsSource = new[]
        {
            new Detail("Released", album.Date), new Detail("First out", album.OriginalDate == album.Date ? null : album.OriginalDate), new Detail("Country", album.Country),
            new Detail("Label", album.Label), new Detail("Catalog no.", album.Catalog), new Detail("Barcode", album.Barcode), new Detail("Format", album.Media),
            new Detail("Type", string.Join(", ", new[] { album.PrimaryType }.Concat(album.SecondaryTypes).OfType<string>())), new Detail("Status", album.Status),
            new Detail("Language", album.Language), new Detail("Genres", string.Join(", ", album.Genres.Take(4))),
        }.Where(d => d.Value is { Length: > 0 }).ToList();
    }

    private sealed record Detail(string Name, string? Value);

    /// <summary>Asks music-id: for the disc's own releases first (by its ID, or its tracks' lengths), then by what's in
    /// the box.</summary>
    private async Task AskAsync(bool withDisc)
    {
        if (App.MusicId() is not { } client)
        {
            FoundText.Text = "Put your music-id server's address in Settings first: it's what's searched.";
            return;
        }
        asking?.Cancel();
        var cancel = (asking = new CancellationTokenSource()).Token;
        var text = SearchBox.Text.Trim();
        if (!withDisc && text.Length == 0)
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
            if (ReleaseChoice.MbidIn(text) is { } mbid)
            {
                if (await client.ReleaseAsync(mbid, cancel) is { } release) found.Insert(0, release);
                else problem = $"music-id has no release {mbid}.";
            }
            else if (text.Length > 0) found.AddRange(await client.FindAsync(text, cancel));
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
                if (ReleaseChoice.Distance(medium, layout) is { } distance && choice.Tags(medium.Position, record.DiscId) is { } album)
                {
                    rows.Add(new ChoiceRow(choice, medium, distance, album));
                    fits++;
                }
            if (fits == 0) others++;
        }
        // The one it's tagged as, then the disc's own, as music-id has them; then the closest in length.
        rows = [.. rows.OrderBy(r => IsWhatItIs(r) ? 0 : r.Choice.By is "discid" or "toc" or "mbid" ? 1 : 2)
            .ThenBy(r => r.Choice.By is "discid" or "toc" or "mbid" ? 0 : Math.Round(r.Distance)).ThenByDescending(r => r.Choice.Score)];
        Choices.ItemsSource = rows;
        Choices.SelectedItem = rows.FirstOrDefault();
        var tracks = layout.AudioTracks.Count();
        FoundText.Text = problem ?? (rows.Count, others) switch
        {
            (0, 0) => "music-id found nothing for it. Try fewer words, or type the songs in Manual.",
            (0, _) => $"music-id found {others} release{(others == 1 ? "" : "s")}, but none with a disc of {tracks} tracks, as this one has.",
            (1, 0) => "One album it could be.",
            (_, 0) => $"{rows.Count} albums it could be. The same disc is often sold under more than one name.",
            _ => $"{rows.Count} that could be this disc, and {others} release{(others == 1 ? "" : "s")} left out: no disc of {tracks} tracks.",
        };
    }

    // ---- Manual ----

    /// <summary>Enter goes to the same box of the next song, as the arrows do up and down.</summary>
    private void Typed_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: TypedTrack track } box || e.Key is not (Key.Enter or Key.Down or Key.Up)) return;
        e.Handled = true;
        var next = typed.IndexOf(track) + (e.Key == Key.Up ? -1 : 1);
        if (next < 0 || next >= typed.Count || TypedTracks.ItemContainerGenerator.ContainerFromIndex(next) is not DependencyObject row) return;
        if (Box(row, box.Tag as string) is not { } other) return;
        other.Focus();
        other.SelectAll();
    }

    private static TextBox? Box(DependencyObject parent, string? tag)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is TextBox box && box.Tag as string == tag) return box;
            if (Box(child, tag) is { } inside) return inside;
        }
        return null;
    }

    /// <summary>A list pasted in one song's box fills the songs from there down.</summary>
    private void Typed_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (sender is not TextBox { DataContext: TypedTrack track } || e.DataObject.GetData(DataFormats.UnicodeText) is not string text) return;
        var names = SongNames.Parse(text);
        if (names.Count < 2) return;
        e.CancelCommand();
        Fill(names, typed.IndexOf(track));
    }

    private void Paste_Click(object sender, RoutedEventArgs e)
    {
        string text;
        try
        {
            text = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            text = "";
        }
        var names = SongNames.Parse(text);
        if (names.Count == 0) StatusText.Text = "There's no list to paste: copy the names of the songs first, one a line.";
        else Fill(names, 0);
    }

    private void Fill(List<string> names, int from)
    {
        var count = Math.Min(names.Count, typed.Count - from);
        for (var i = 0; i < count; i++) typed[from + i].Title = names[i];
        StatusText.Text = names.Count == typed.Count - from ? "" : $"{names.Count} names pasted, for {typed.Count - from} songs: check that they line up.";
    }

    private void ShowCover(CoverSource? cover, string text)
    {
        TypedCover.Cover = cover;
        TypedCoverText.Text = text;
        NoCoverButton.IsEnabled = cover is not null;
    }

    private void CoverFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "The album's cover", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif;*.tif;*.tiff" };
        if (dialog.ShowDialog(this) != true) return;
        if (Covers.FromFile(dialog.FileName, App.Settings.CoverSize) is not { } cover)
        {
            StatusText.Text = $"{Path.GetFileName(dialog.FileName)} isn't a picture CD Keeper can use.";
            return;
        }
        (ownCover, coverFrom, noCover) = (cover, null, false);
        CoverChoices.SelectedItem = null;
        ShowCover(Covers.Of(cover), Path.GetFileName(dialog.FileName));
    }

    private void NoCover_Click(object sender, RoutedEventArgs e)
    {
        (ownCover, coverFrom, noCover) = (null, null, true);
        CoverChoices.SelectedItem = null;
        ShowCover(null, "None.");
    }

    private async void CoverBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await FindCoversAsync();
    }

    private async void CoverSearch_Click(object sender, RoutedEventArgs e) => await FindCoversAsync();

    /// <summary>Lists the covers of every release by a name, one for each picture's album: its tracks don't matter.</summary>
    private async Task FindCoversAsync()
    {
        if (CoverSearchBox.Text.Trim().Length == 0 && TypedAlbum.Text.Trim().Length > 0) CoverSearchBox.Text = $"{TypedAlbum.Text.Trim()} - {TypedArtist.Text.Trim()}".TrimEnd(' ', '-');
        var text = CoverSearchBox.Text.Trim();
        if (text.Length == 0)
        {
            CoverFoundText.Text = "Type an album's name first, with or without its artist.";
            return;
        }
        if (App.MusicId() is not { } client)
        {
            CoverFoundText.Text = "Put your music-id server's address in Settings first: it's what's searched.";
            return;
        }
        coverAsking?.Cancel();
        var cancel = (coverAsking = new CancellationTokenSource()).Token;
        CoverFoundText.Text = "Looking for covers…";
        CoverSearchButton.IsEnabled = false;
        try
        {
            var found = ReleaseChoice.MbidIn(text) is { } mbid ? (await client.ReleaseAsync(mbid, cancel) is { } one ? [one] : []) : await client.FindAsync(text, cancel);
            var rows = found.Where(c => c.Media.Count > 0).Select(c => c.Tags(c.Media[0].Position, null)).OfType<AlbumTags>().DistinctBy(a => a.ReleaseMbid)
                .Select(a => (Album: a, Cover: Covers.Of(a))).Where(p => p.Cover is not null).Select(p => new CoverRow(p.Album, p.Cover!)).ToList();
            CoverChoices.ItemsSource = rows;
            CoverFoundText.Text = (rows.Count, found.Count) switch
            {
                (0, 0) => "Nothing by that name. Try fewer words.",
                (0, _) => "Found it, but nobody has added a cover for it. Try another name, or a picture of your own.",
                _ => $"{rows.Count} cover{(rows.Count == 1 ? "" : "s")}: click the one you want.",
            };
        }
        catch (MusicIdException exception)
        {
            CoverFoundText.Text = exception.Message;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            CoverSearchButton.IsEnabled = true;
        }
    }

    private void CoverChoices_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CoverChoices.SelectedItem is not CoverRow row) return;
        (ownCover, coverFrom, noCover) = (null, row.Album, false);
        ShowCover(row.Cover, $"{row.Title}'s.");
    }

    // ---- Tagging it ----

    private async void Tag_Click(object sender, RoutedEventArgs e)
    {
        // It may have been tagged again since the window opened, with the rest of its set.
        if (App.Library?.Find(record.DiscId) is { } now) record = now;
        AlbumTags? album;
        var right = false;
        if (FindTab.IsChecked == true)
        {
            if (Choices.SelectedItem is not ChoiceRow row)
            {
                StatusText.Text = "Pick the album first, or type its songs in Manual.";
                return;
            }
            album = row.Album;
            // Tagged before CD Keeper kept everything published of it: tagged again, it gets it all.
            right = IsWhatItIs(row) && record.Published.Length > 0;
        }
        else
        {
            if (TypedAlbum.Text.Trim().Length == 0)
            {
                StatusText.Text = "Type the album's name first.";
                TypedAlbum.Focus();
                return;
            }
            var disc = int.TryParse(TypedDisc.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var d) && d is >= 1 and <= 99 ? d : 1;
            var discs = int.TryParse(TypedDiscs.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var n) && n is >= 1 and <= 99 ? n : 1;
            album = ReleaseTags.Typed(record.Disc, TypedAlbum.Text, TypedArtist.Text, TypedYear.Text,
                [.. typed.Select(t => (t.Title, (string?)t.Artist))], disc, Math.Max(disc, discs));
            if (basis is not null) album = ReleaseTags.Edited(basis, album);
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
            if (right) keeper.Confirm(record);
            else if (FindTab.IsChecked == true) await keeper.RetagAsync(record, album);
            else
            {
                var cover = ownCover ?? (coverFrom is null ? null : await keeper.CoverAsync(coverFrom));
                if (coverFrom is not null && cover is null)
                {
                    StatusText.Text = "Not tagged: that cover couldn't be fetched. Try again, or pick another.";
                    TagButton.IsEnabled = true;
                    return;
                }
                await keeper.RetagAsync(record, album, picked: cover, noCover: noCover);
            }
            if (!afterRead) DialogResult = true;
            Close();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            StatusText.Text = $"Not tagged: {exception.Message}";
            TagButton.IsEnabled = true;
        }
    }
}
