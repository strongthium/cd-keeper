using System.Windows;
using System.Windows.Interop;
using Strongthium.CdKeeper.Files;
using Strongthium.CdKeeper.Line;

namespace Strongthium.CdKeeper.App;

/// <summary>Asks before a kept disc is removed, and how: its files to the Recycle Bin (or for good, said so, where the drive
/// has none), or only off the list. The rest of its set can go with it.</summary>
public sealed partial class RemoveWindow : Window
{
    private readonly DiscRecord record;
    private readonly List<DiscRecord> set;
    // What the window says will happen is what does.
    private bool forGood;

    private RemoveWindow(DiscRecord record)
    {
        InitializeComponent();
        this.record = record;
        set = App.Library?.SetOf(record) ?? [record];
        Heading.Text = $"Remove {record.Title}?";
        DiscText.Text = record.Artist + (record.DiscTotal > 1 ? $" · disc {record.DiscNumber} of {record.DiscTotal}" : "");
        FolderText.Text = record.Folder;
        CoverPicture.Cover = Covers.Of(record);
        if (set.Count > 1)
        {
            SetBox.Content = set.Count == 2 ? "The other disc of it too" : $"The other {set.Count - 1} discs of it too";
            SetBox.Visibility = Visibility.Visible;
        }
        Say();
    }

    /// <summary>The discs that were removed; none when it was left.</summary>
    private int Removed { get; set; }

    /// <summary>Asks, and removes. Returns how many discs were removed.</summary>
    public static int Ask(Window owner, DiscRecord record)
    {
        var window = new RemoveWindow(record) { Owner = owner };
        window.ShowDialog();
        return window.Removed;
    }

    private List<DiscRecord> Going => SetBox.IsChecked == true ? set : [record];

    private void Say()
    {
        var songs = Going.Sum(r => r.Files.Count);
        var there = Program.Sample || Going.Any(r => r.Files.Any(File.Exists));
        var files = Going.SelectMany(r => r.Files).Where(File.Exists).ToList();
        forGood = !Program.Sample && there && !RecycleBin.Takes(files);
        var whose = Going.Count == 1 ? "Its" : "Their";
        BinButton.IsEnabled = there;
        BinButton.Content = forGood ? "Delete for good" : "Move to the Recycle Bin";
        WhatText.Text = (!there ? $"{whose} files are gone already."
            : forGood ? $"{whose} {songs} songs will be deleted for good: the Recycle Bin of the drive they're on is switched off, or hasn't the room. They can't be put back."
            : $"{whose} {songs} songs go to the Recycle Bin, where they can be put back from.")
            + (Going.Count == 1 ? " Put the disc in again to back it up again." : " Put the discs in again to back them up again.");
        ListButton.Content = there ? "Keep the files" : "Take it off the list";
    }

    private void Set_Changed(object sender, RoutedEventArgs e) => Say();

    private async void Bin_Click(object sender, RoutedEventArgs e)
    {
        var window = new WindowInteropHelper(this).Handle;
        await RemoveAsync(forGood ? RecycleBin.DeleteForGood : files => RecycleBin.Send(files, window));
    }

    private async void List_Click(object sender, RoutedEventArgs e) => await RemoveAsync(null);

    private async Task RemoveAsync(Action<IReadOnlyList<string>>? bin)
    {
        BinButton.IsEnabled = ListButton.IsEnabled = SetBox.IsEnabled = false;
        try
        {
            foreach (var disc in Going.ToList())
            {
                if (App.Keeper is { } keeper) await keeper.RemoveAsync(disc, bin);
                else App.Library?.Remove(disc);
                Removed++;
            }
            Close();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = $"Not removed: {exception.Message}" + (Removed > 0 ? $" {Removed} of the discs went." : "");
            StatusText.Visibility = Visibility.Visible;
            // Some may have gone, and the rest are as they were: closed and opened again, it asks about what's left.
            BinButton.IsEnabled = ListButton.IsEnabled = SetBox.IsEnabled = Removed == 0;
        }
    }
}
