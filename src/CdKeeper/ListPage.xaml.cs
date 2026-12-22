using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Strongthium.CdKeeper.Line;

namespace Strongthium.CdKeeper.App;

/// <summary>A disc in one of the lists: a kept one has its record, to pick what it is.</summary>
public sealed record ListItem(string Glyph, string Title, string Subtitle, string Detail, string? Folder, DiscRecord? Record = null, CoverSource? Cover = null, string Published = "")
{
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
        if (App.Keeper is { } keeper) keeper.Changed += _ => Dispatcher.BeginInvoke(Show);
        if (App.Library is { } library) library.Changed += (_, _) => Dispatcher.BeginInvoke(Show);
        Show();
    }

    private void Show()
    {
        var items = kind switch
        {
            ListKind.Queue => Queue(),
            ListKind.Kept => Records(DiscStanding.Kept),
            _ => [.. Records(DiscStanding.NeedsTags), .. Records(DiscStanding.ReadAgain)],
        };
        Items.ItemsSource = items;
        var incomplete = kind == ListKind.Kept ? App.Keeper?.Incomplete ?? 0 : 0;
        CompleteButton.Visibility = incomplete > 0 ? Visibility.Visible : Visibility.Collapsed;
        CompleteText.Text = $"Add all details and art to {incomplete} disc{(incomplete == 1 ? "" : "s")}";
        Empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Summary.Text = kind switch
        {
            ListKind.Queue => items.Count == 0 ? "" : $"{items.Count} discs since CD Keeper started.",
            ListKind.Kept => items.Count == 0 ? "" : $"{items.Count} discs kept, in {App.Settings.MusicFolder}.",
            _ => items.Count == 0 ? "" : "Tagged as soon as music-id knows them: it's asked when CD Keeper starts, every six hours, and when you ask.",
        };
    }

    private static List<ListItem> Queue() =>
        [.. App.Jobs.Where(j => j.Stage is not (Stage.Looking or Stage.NotAudio)).Select(j => new ListItem(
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
            j.Record is null ? Covers.Of(j.Expected) : Covers.Of(j.Record),
            j.Record?.Published ?? (j.Expected is { Identified: true } expected ? expected.Published : "")))];

    private static List<ListItem> Records(DiscStanding standing) =>
        App.Library is not { } library ? [] : [.. library.All.Where(r => r.Standing == standing)
            // The discs of a set together, in order, where the newest of them goes.
            .GroupBy(r => r.Set).OrderByDescending(s => s.Max(r => r.When)).SelectMany(s => s.OrderBy(r => r.DiscNumber)).Select(r => new ListItem(
            standing switch { DiscStanding.Kept => "\uE73E", DiscStanding.NeedsTags => "\uE8EC", _ => "\uE7BA" },
            r.Title,
            $"{r.Artist}" + (r.DiscTotal > 1 ? $" · disc {r.DiscNumber} of {r.DiscTotal}" : "") + $" · {r.When:yyyy-MM-dd HH:mm}",
            r.Result,
            r.Folder,
            r,
            Covers.Of(r),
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
            Summary.Text = "Tagged. It's on the Kept page" + (record.Standing == DiscStanding.ReadAgain ? ", once it's read again." : ".");
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ListItem { Record: { } record } } || Window.GetWindow(this) is not { } window) return;
        var removed = RemoveWindow.Ask(window, record);
        if (removed > 0) Summary.Text = removed == 1 ? $"Removed {record.Title}." : $"Removed {removed} discs of {record.Title}.";
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ListItem { Folder: { } folder } } && Directory.Exists(folder))
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
    }
}
