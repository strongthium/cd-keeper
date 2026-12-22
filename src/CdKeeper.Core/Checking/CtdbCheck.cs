using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.Checking;

/// <summary>A track checked against CTDB: its CRC, and how many people's reads CTDB holds with the same (0: none).</summary>
public sealed record TrackCheck(int Number, uint Crc, int Confidence)
{
    public bool Accurate => Confidence > 0;
}

/// <summary>A disc checked against CTDB, at a shift from the read offset it was read with (0 when that was right).</summary>
public sealed record DiscCheck(int Shift, IReadOnlyList<TrackCheck> Tracks, uint DiscCrc, int DiscConfidence)
{
    public bool Accurate => Tracks.All(t => t.Accurate);
}

/// <summary>
/// Checking audio against CTDB, by the ranges CTDB counts (as CUETools defines them, and as checked against a real disc
/// with 18 matching reads in CTDB). All are plain CRC-32s of the offset-corrected audio, 4 bytes a sample, counted from
/// track 1's start (hidden audio before it isn't counted). CTDB splits a disc of N samples into strides of 5,880, the
/// last stride taking the remainder too: the first track leaves out its first 5,880 samples (half the first stride's
/// 11,760 sixteen-bit words), the last track its last 5,880 + N mod 5,880; the disc's CRC covers what the tracks' do,
/// from the one to the other.
/// </summary>
public static class CtdbCheck
{
    public const int Stride = 5880;

    /// <summary>The furthest a read offset can be from CTDB's, either way: just under a stride.</summary>
    public const int ShiftRange = Stride - 1;

    /// <summary>The samples left out at the end: the last stride and what's left over.</summary>
    public static long Tail(DiscLayout layout)
    {
        var length = Length(layout);
        return Stride + length % Stride;
    }

    /// <summary>The samples from track 1's start to the end of the audio.</summary>
    public static long Length(DiscLayout layout) => ((long)layout.AudioEnd - FirstStart(layout)) * Cd.SamplesPerSector;

    private static int FirstStart(DiscLayout layout) => layout.AudioTracks.First().Start;

    /// <summary>Each audio track's range as CTDB counts it, in samples from sector 0.</summary>
    public static List<(int Number, long First, long End)> Windows(DiscLayout layout)
    {
        var tracks = TrackSamples.Of(layout);
        var origin = (long)FirstStart(layout) * Cd.SamplesPerSector;
        var end = origin + Length(layout) - Tail(layout);
        var windows = new List<(int, long, long)>();
        for (var i = 0; i < tracks.Count; i++)
        {
            var (number, first, last) = tracks[i];
            if (i == 0) first = origin + Stride;
            if (i == tracks.Count - 1) last = end;
            windows.Add((number, first, Math.Max(first, last)));
        }
        return windows;
    }

    /// <summary>The disc's range as CTDB counts it, in samples from sector 0.</summary>
    public static (long First, long End) DiscWindow(DiscLayout layout)
    {
        var origin = (long)FirstStart(layout) * Cd.SamplesPerSector;
        return (origin + Stride, origin + Length(layout) - Tail(layout));
    }

    /// <summary>The CRC of a range of the audio, read in pieces.</summary>
    public static uint Crc(IDiscAudio audio, long first, long end, int shift = 0)
    {
        var register = Crc32.Start;
        var buffer = new byte[1 << 20];
        for (var at = first; at < end; at += buffer.Length / 4)
        {
            var count = (int)Math.Min(buffer.Length / 4, end - at);
            audio.Read(at, buffer.AsSpan(0, count * 4), shift);
            register = Crc32.Update(register, buffer.AsSpan(0, count * 4));
        }
        return Crc32.Finish(register);
    }

    /// <summary>Checks every track, and the disc, against CTDB's entries, at <paramref name="shift"/> samples from the read's
    /// own offset. A track's confidence is that of every entry with its CRC.</summary>
    public static DiscCheck Check(IDiscAudio audio, IReadOnlyList<CtdbEntry> entries, int shift = 0)
    {
        var windows = Windows(audio.Layout);
        var tracks = new List<TrackCheck>();
        for (var i = 0; i < windows.Count; i++)
        {
            var (number, first, end) = windows[i];
            var crc = Crc(audio, first, end, shift);
            tracks.Add(new TrackCheck(number, crc, entries.Where(e => e.TrackCrcs[i] == crc).Sum(e => e.Confidence)));
        }
        var (discFirst, discEnd) = DiscWindow(audio.Layout);
        var discCrc = Crc(audio, discFirst, discEnd, shift);
        return new DiscCheck(shift, tracks, discCrc, entries.Where(e => e.Crc == discCrc).Sum(e => e.Confidence));
    }

    /// <summary>
    /// Finds how far the read's offset is from CTDB's: slides the longest track's range over every shift CTDB allows and
    /// keeps those where its CRC is one CTDB has, then checks the whole disc at each. Best first; more than one when CTDB
    /// has pressings a few samples apart. Empty when no shift gives a track CTDB has: the disc is another pressing, or
    /// read badly there. The audio is read twice, as a stream.
    /// </summary>
    public static IReadOnlyList<DiscCheck> FindShifts(IDiscAudio audio, IReadOnlyList<CtdbEntry> entries, int range = ShiftRange)
    {
        if (entries.Count == 0) return [];
        var windows = Windows(audio.Layout);
        var index = Enumerable.Range(0, windows.Count).MaxBy(i => windows[i].End - windows[i].First);
        var (_, first, end) = windows[index];
        var length = end - first;
        if (length <= 0) return [];
        var wanted = entries.Select(e => e.TrackCrcs[index]).ToHashSet();

        // The window starts at -range; its front and end move along as two streams.
        var leaving = new SampleStream(audio, first - range);
        var coming = new SampleStream(audio, end - range);
        var sliding = InitialWindow(audio, first - range, length);
        var found = new List<int>();
        for (var shift = -range; ; shift++)
        {
            if (wanted.Contains(sliding.Value)) found.Add(shift);
            if (shift == range) break;
            sliding.Slide(leaving.Next(), coming.Next());
        }
        return [.. found.Select(shift => Check(audio, entries, shift))
            .OrderByDescending(c => c.Tracks.Sum(t => t.Confidence)).ThenBy(c => Math.Abs(c.Shift))];
    }

    /// <summary>The sliding CRC at its first place, its register worked out as the window streams past.</summary>
    private static Crc32.Sliding InitialWindow(IDiscAudio audio, long first, long length)
    {
        var buffer = new byte[1 << 20];
        uint linear = 0;
        for (long at = 0; at < length; at += buffer.Length / 4)
        {
            var count = (int)Math.Min(buffer.Length / 4, length - at);
            audio.Read(first + at, buffer.AsSpan(0, count * 4));
            linear = Crc32.Update(linear, buffer.AsSpan(0, count * 4));
        }
        return new Crc32.Sliding(length * 4, linear, 4);
    }

    /// <summary>Samples one at a time, from a buffer refilled as it empties.</summary>
    private sealed class SampleStream(IDiscAudio audio, long at)
    {
        private readonly byte[] buffer = new byte[4 * 65536];
        private int used = 65536;

        public ReadOnlySpan<byte> Next()
        {
            if (used == 65536)
            {
                audio.Read(at, buffer);
                at += 65536;
                used = 0;
            }
            return buffer.AsSpan(4 * used++, 4);
        }
    }
}
