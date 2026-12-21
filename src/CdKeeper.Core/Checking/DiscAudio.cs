using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Reading;

namespace Strongthium.CdKeeper.Checking;

/// <summary>
/// A disc's audio to check: from a read (<see cref="DiscRip"/>), or later from the files it was kept in. Samples are
/// numbered from the first track's start (sector 0) and corrected for the read offset; <c>shift</c> moves them by that
/// many samples more, as another offset would, with silence where there's nothing.
/// </summary>
public interface IDiscAudio
{
    DiscLayout Layout { get; }

    /// <summary>4 bytes a sample, left then right, little-endian.</summary>
    void Read(long first, Span<byte> into, int shift = 0);
}

/// <summary>A read's audio.</summary>
public sealed class RipAudio(DiscRip rip) : IDiscAudio
{
    public DiscLayout Layout => rip.Disc.Layout;

    public void Read(long first, Span<byte> into, int shift = 0) => rip.Audio.Samples(first, into, rip.ReadOffset + shift);
}

/// <summary>Where each audio track's samples are, as the checksums count them.</summary>
public static class TrackSamples
{
    /// <summary>The first sample of each audio track and the one after its last, in the order of the tracks.</summary>
    public static List<(int Number, long First, long End)> Of(DiscLayout layout)
    {
        var tracks = new List<(int, long, long)>();
        for (var i = 0; i < layout.Tracks.Count; i++)
            if (layout.Tracks[i].Audio)
                tracks.Add((layout.Tracks[i].Number, (long)layout.Tracks[i].Start * Cd.SamplesPerSector, (long)layout.End(i) * Cd.SamplesPerSector));
        return tracks;
    }
}
