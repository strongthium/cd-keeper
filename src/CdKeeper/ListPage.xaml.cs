using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Strongthium.CdKeeper.Line;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.App;

/// <summary>A disc in one of the lists: a kept one has its record, to pick what it is. Its cover and folder are only
/// looked for on the disk when its line comes into sight.</summary>
public sealed record ListItem(string Glyph, string Title, string Subtitle, string Detail, string? Folder, DiscRecord? Record = null, DiscRecord? Filed = null, AlbumTags? Expected = null, string Published = "")
{
    public CoverSource? Cover => Filed is null ? Covers.Of(Expected) : Covers.Of(Filed);
    public Visibility PublishedShown => Published.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FolderShown => Folder is not null && Directory.Exists(Folder) ? Visibility.Visible : Visibility.Collapsed;
    public Visibility PickShown => Record is not null ? Visibility.Visible : Visibility.Collapsed;
    public string PickText => Record is { Standing: DiscStanding.Kept } or { ReleaseMbid: not null } or { ByHand: true } ? "Change the album…" : "Choose the album…";
}

/// <summary>Which list a page shows.</summary>
public enum ListKind { Queue, Kept, NeedsTags }

/// <summary>
/// The Queue (discs read and being written, and those done this time), Kept (every album kept), and Needs tags (discs
/// music-id didn't know, and those to be read again), kept up to date as the line goes.
/// </summary>
public sealed partial class ListPage : UserControl
{
    private readonly ListKind kind;
    private readonly ObservableCollection<ListItem> shown = [];

    public ListPage(ListKind kind)
    {
        InitializeComponent();
        this.kind = kind;
        (TitleText.Text, EmptyGlyph.Text, EmptyHeading.Text, EmptyDetail.Text) = kind switch
        {
            ListKind.Queue => ("Queue", "\uE823", "Nothing on its way",
                "Discs that have been read go here while they're tagged and written, after the drive has ejected them, and stay here once they're kept."),
            ListKind.Kept => ("Kept", "\uE93C", "No albums kept yet", "Every album CD Keeper keeps goes here, with how it was checked."),
            _ => ("Needs tags", "\uE8EC", "Nothing needs a hand",
                "Discs music-id didn't know are kept anyway and wait here, to be tagged when it knows them; and discs to be read again."),
        };
        AskButton.Visibility = kind == ListKind.NeedsTags && (App.Keeper is not null || Program.Sample) ? Visibility.Visible : Visibility.Collapsed;
        Items.ItemsSource = shown;
        App.Store.Changed += (_, _) => Dispatcher.BeginInvoke(Show);
        if (kind == ListKind.Queue && App.Keeper is { } keeper) keeper.Changed += _ => Dispatcher.BeginInvoke(Show);
        if (App.Library is { } library) library.Changed += (_, _) => Dispatcher.BeginInvoke(Show);
        Show();
    }

    private void Show()
    {
        var most = App.Settings.ListLength;
        var jobs = kind == ListKind.Queue ? App.Jobs.Where(j => j.Stage is not (Stage.Looking or Stage.NotAudio)).ToList() : [];
        List<ListItem> items = kind switch
        {
            // One still on its way is always listed.
            ListKind.Queue => [.. jobs.Where((j, n) => most <= 0 || n < most || !j.Finished).Select(Item)],
            ListKind.Kept => Records(most, DiscStanding.Kept),
            // Every one of these waits for something: none is left out.
            _ => Records(0, DiscStanding.NeedsTags, DiscStanding.ReadAgain),
        };
        Put(items);
        var incomplete = kind == ListKind.Kept ? App.Keeper?.Incomplete ?? 0 : 0;
        CompleteButton.Visibility = incomplete > 0 ? Visibility.Visible : Visibility.Collapsed;
        CompleteText.Text = $"Add all details and art to {incomplete} disc{(incomplete == 1 ? "" : "s")}";
        Empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Summary.Text = kind switch
        {
            ListKind.Queue => items.Count == 0 ? "" : Many(jobs.Count) + " since CD Keeper started." + Listed(items.Count, jobs.Count),
            ListKind.Kept => items.Count == 0 ? "" : $"{Many(App.Library!.Count(DiscStanding.Kept))} kept, in {App.Settings.MusicFolder}." + Listed(items.Count, App.Library.Count(DiscStanding.Kept)),
            _ => items.Count == 0 ? "" : "Tagged as soon as music-id knows them: it's asked when CD Keeper starts, every six hours, and when you ask.",
        };
    }

    private static string Many(int discs) => discs == 1 ? "1 disc" : $"{discs} discs";

    private static string Listed(int listed, int all) => listed < all ? $" The {listed} most recent are listed; Settings can list more." : "";

    /// <summary>Changes only the lines that are different, so the list stays where it's scrolled to.</summary>
    private void Put(List<ListItem> items)
    {
        var staying = new HashSet<ListItem>(items);
        for (var i = shown.Count - 1; i >= 0; i--)
            if (!staying.Contains(shown[i])) shown.RemoveAt(i);
        for (var i = 0; i < items.Count; i++)
        {
            if (i < shown.Count && shown[i] == items[i]) continue;
            var at = shown.IndexOf(items[i]);
            if (at > i) shown.Move(at, i);
            else shown.Insert(i, items[i]);
        }
        while (shown.Count > items.Count) shown.RemoveAt(shown.Count - 1);
    }

    private static ListItem Item(DiscJob j) => new(
            j.Stage switch { Stage.Done when j.Record is { Standing: DiscStanding.ReadAgain } => "\uE7BA", Stage.Done when j.Record is { Standing: DiscStanding.NeedsTags } => "\uE8EC", Stage.Done => "\uE73E", Stage.Failed => "\uE783", Stage.AlreadyKept => "\uE946", _ => "\uE823" },
            j.Title.Length > 0 ? j.Title : "An audio CD",
            $"{(j.Artist.Length > 0 ? j.Artist + " · " : "")}" + (j.Record is { DiscTotal: > 1 } r ? $"disc {r.DiscNumber} of {r.DiscTotal} · " : "") + $"{j.Drive.Letter} · {j.Started:HH:mm}",
            j.Stage switch
            {
                Stage.Reading or Stage.ReadingAgain => "Being read: " + j.HowFar,
                Stage.Checking => "Being read: " + j.Message,
                Stage.Waiting => "Read and ejected: waiting to be written.",
                Stage.Writing => j.Message,
                _ => j.Message,
            },
            j.Record?.Folder,
            null,
            j.Record,
            j.Expected,
            j.Record?.Published ?? (j.Expected is { Identified: true } expected ? expected.Published : ""));

    private static List<ListItem> Records(int most, params DiscStanding[] standings) =>
        App.Library is not { } library ? [] : [.. library.Recent(most, standings).Select(r => new ListItem(
            r.Standing switch { DiscStanding.Kept => "\uE73E", DiscStanding.NeedsTags => "\uE8EC", _ => "\uE7BA" },
            r.Title,
            $"{r.Artist}" + (r.DiscTotal > 1 ? $" · disc {r.DiscNumber} of {r.DiscTotal}" : "") + $" · {r.When:yyyy-MM-dd HH:mm}",
            r.Result,
            r.Folder,
            r,
            r,
            null,
            r.Published))];

    private async void Ask_Click(object sender, RoutedEventArgs e)
    {
        if (App.Keeper is not { } keeper)
        {
            Summary.Text = "This is the sample: music-id isn't asked.";
            return;
        }
        AskButton.IsEnabled = false;
        try
        {
            Summary.Text = "Checking the files, and asking music-id…";
            var right = await keeper.CheckKeptAsync(now: true);
            var tagged = await keeper.RecheckAsync();
            var matched = right == 0 ? "" : $"{right} disc{(right == 1 ? "" : "s")} match{(right == 1 ? "es" : "")} CTDB after all, without being read again. ";
            Summary.Text = matched + (tagged == 0 ? "music-id doesn't know any more of these yet." : $"Tagged {tagged} disc{(tagged == 1 ? "" : "s")}: they're on the Kept page now.");
        }
        finally
        {
            AskButton.IsEnabled = true;
        }
    }

    private async void Complete_Click(object sender, RoutedEventArgs e)
    {
        if (App.Keeper is not { } keeper) return;
        CompleteButton.IsEnabled = false;
        try
        {
            var done = await keeper.CompleteAsync(new Progress<string>(title => Summary.Text = $"Getting everything published of {title}…"));
            var left = keeper.Incomplete;
            Summary.Text = $"{done} disc{(done == 1 ? " has" : "s have")} all their details and art now." + (left > 0 ? $" {left} couldn't be done: music-id or the Cover Art Archive didn't answer, or a file is in use." : "");
        }
        finally
        {
            CompleteButton.IsEnabled = true;
        }
    }

    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ListItem { Record: { } record } } && Window.GetWindow(this) is { } window && PickWindow.Open(window, record))
            Say("Tagged. It's on the Kept page" + (record.Standing == DiscStanding.ReadAgain ? ", once it's read again." : "."));
    }

    /// <summary>Says what was done, once the list has been shown again for it, which says how many there are.</summary>
    private void Say(string done) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Summary.Text = done);

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ListItem { Record: { } record } } || Window.GetWindow(this) is not { } window) return;
        var removed = RemoveWindow.Ask(window, record);
        if (removed > 0) Say(removed == 1 ? $"Removed {record.Title}." : $"Removed {removed} discs of {record.Title}.");
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ListItem { Folder: { } folder } } && Directory.Exists(folder))
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
    }
}
