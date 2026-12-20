namespace Strongthium.CdKeeper.Drives;

/// <summary>What a CD holds, in its own units: sectors of 2,352 bytes, 75 a second, each 588 stereo samples of 16 bits.</summary>
public static class Cd
{
    public const int SectorBytes = 2352;
    public const int SamplesPerSector = 588;
    public const int SectorsPerSecond = 75;

    /// <summary>The C2 error bits a drive can send with a sector: one bit for each of its bytes.</summary>
    public const int C2Bytes = SectorBytes / 8;

    /// <summary>The two seconds of lead-in before the first sector: MusicBrainz and the cue sheet count from there.</summary>
    public const int LeadIn = 150;

    /// <summary>A sector's place as minutes, seconds and frames, the way a CD's table of contents and a cue sheet write it.</summary>
    public static string Msf(int sectors) => $"{sectors / (60 * SectorsPerSecond):00}:{sectors / SectorsPerSecond % 60:00}:{sectors % SectorsPerSecond:00}";
}

/// <summary>A track in a CD's table of contents: where it starts (a sector number from the first track, so usually 0
/// for track 1), and what it is.</summary>
public sealed record TrackEntry(int Number, int Start, bool Audio = true, bool PreEmphasis = false, bool CopyPermitted = false)
{
    /// <summary>A data track: on an Enhanced CD the last, in a session of its own; on a Mixed Mode CD the first.</summary>
    public bool Data => !Audio;
}

/// <summary>A CD's table of contents: its tracks in order and where the disc ends (the lead-out).</summary>
public sealed record DiscLayout(IReadOnlyList<TrackEntry> Tracks, int LeadOut)
{
    /// <summary>Where a track ends: the next track's start, or the lead-out. A data track in a session of its own after
    /// the audio leaves a gap of 11,400 sectors before it, which isn't the last audio track's.</summary>
    public int End(int index) => index + 1 < Tracks.Count ? Tracks[index + 1].Start - (Tracks[index + 1].Data && Tracks[index].Audio ? SessionGap : 0) : LeadOut;

    /// <summary>The lead-out of a session and the lead-in of the next, between an Enhanced CD's audio and its data.</summary>
    public const int SessionGap = 11_400;

    public IEnumerable<TrackEntry> AudioTracks => Tracks.Where(track => track.Audio);

    /// <summary>Where the audio ends: the lead-out, or on an Enhanced CD the end of the last audio track.</summary>
    public int AudioEnd
    {
        get
        {
            for (var i = Tracks.Count - 1; i >= 0; i--)
                if (Tracks[i].Audio) return End(i);
            return 0;
        }
    }
}
