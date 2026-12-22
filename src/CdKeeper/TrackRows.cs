using System.ComponentModel;
using System.Windows;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Line;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.App;

/// <summary>A track of a disc beside the track it should be: where it starts and how long it is on the disc, and what
/// it's called and how long it is where the album's published.</summary>
public sealed class TrackRow : INotifyPropertyChanged
{
    private TrackRow(DiscLayout layout, int index, TrackTags? expected)
    {
        var track = layout.Tracks[index];
        Number = track.Number;
        First = track.Start;
        End = layout.End(index);
        Title = expected?.Title ?? $"Track {track.Number}";
        Start = Times.Text((First - layout.Tracks[0].Start) / (double)Cd.SectorsPerSecond);
        var seconds = (End - First) / (double)Cd.SectorsPerSecond;
        Length = Times.Text(seconds);
        Expected = expected?.Length is { } ms ? Times.Text(ms / 1000.0) : "";
        // A few seconds is only the gap between songs counted with one or the other.
        Off = expected?.Length is { } length && Math.Abs(length / 1000.0 - seconds) > 5;
    }

    public static List<TrackRow> Of(DiscLayout layout, AlbumTags? album) =>
        [.. layout.AudioTracks.Select(t => new TrackRow(layout, layout.Tracks.ToList().IndexOf(t), album?.Tracks.FirstOrDefault(x => x.Number == t.Number)))];

    public int Number { get; }
    public int First { get; }
    public int End { get; }
    public string Title { get; }
    /// <summary>Where it starts on the disc.</summary>
    public string Start { get; }
    /// <summary>How long it is on the disc.</summary>
    public string Length { get; }
    /// <summary>How long it should be; blank when that isn't known.</summary>
    public string Expected { get; }
    /// <summary>Whether it's a good deal longer or shorter than it should be.</summary>
    public bool Off { get; }
    public FontWeight ExpectedWeight => Off ? FontWeights.SemiBold : FontWeights.Normal;

    /// <summary>How it's going, in a few words: being read, read, or what CTDB says of it.</summary>
    public string State
    {
        get => state;
        private set
        {
            if (state == value) return;
            state = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(State)));
        }
    }

    private string state = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Shows how far the disc has got.</summary>
    public void Show(DiscJob job, int discFirst, int discEnd)
    {
        var reached = job.Stage == Stage.Reading ? discFirst + (job.Done ?? 0) * (discEnd - discFirst) : discEnd;
        State = job.Stage is Stage.Looking ? ""
            : job.Checks.TryGetValue(Number, out var people) ? people > 0 ? $"Matches CTDB ({people})" : "Doesn't match CTDB"
            : reached >= End ? "Read"
            : reached > First ? "Being read" : "";
    }
}
