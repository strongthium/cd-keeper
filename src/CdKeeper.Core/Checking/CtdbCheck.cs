using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.Checking;

/// <summary>A track checked against CTDB: its CRC, how many people's reads CTDB holds with the same (0: none), and how many
/// samples on from the read's own offset they have it: another pressing's place.</summary>
public sealed record TrackCheck(int Number, uint Crc, int Confidence, int Shift = 0)
{
    public bool Accurate => Confidence > 0;

    /// <summary>Its CRC where the read has it, whatever CTDB's pressings have.</summary>
    public uint OwnCrc { get; init; } = Crc;
}

/// <summary>An entry of CTDB's that a read matches, at a shift from the read's own offset, and the tracks that do, by their
/// places from 0.</summary>
public sealed record Pressing(CtdbEntry Entry, int Shift, IReadOnlyList<int> Tracks);

/// <summary>A disc checked against CTDB, at a shift from the read offset it was read with (0 when that was right).</summary>
public sealed record DiscCheck(int Shift, IReadOnlyList<TrackCheck> Tracks, uint DiscCrc, int DiscConfidence)
{
    /// <summary>Every track is somebody else's copy too, and the ranges that matched leave nothing out.</summary>
    public bool Accurate => Whole && Tracks.All(t => t.Accurate);

    /// <summary>Whether the ranges that matched take in everything CTDB counts.</summary>
    public bool Whole { get; init; } = true;

    /// <summary>The entries the read matches, those with the most tracks first.</summary>
    public IReadOnlyList<Pressing> Pressings { get; init; } = [];

    internal IReadOnlyList<(int Shift, uint Crc)>[] Hits { get; init; } = [];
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
    /// Compares every track with every entry, at every shift CTDB allows. CTDB's entries for a disc are its pressings,
    /// whose audio starts up to a few thousand samples apart, so a good read can match one person's copy where it is and
    /// three hundred others' a little way off. Each track's range slides along the audio, and the shifts where its CRC is
    /// one CTDB has are kept. The audio is read once.
    /// </summary>
    public static DiscCheck Compare(IDiscAudio audio, IReadOnlyList<CtdbEntry> entries, CancellationToken cancel = default) =>
        Compare(audio, entries, null, null, cancel);

    /// <summary>The same, for only the tracks at these places, the others as they were found <paramref name="before"/>.</summary>
    public static DiscCheck Compare(IDiscAudio audio, IReadOnlyList<CtdbEntry> entries, DiscCheck? before, IReadOnlyCollection<int>? only, CancellationToken cancel = default)
    {
        var windows = Windows(audio.Layout);
        var crcs = before?.Tracks.Select(t => t.OwnCrc).ToArray() ?? new uint[windows.Count];
        var hits = before?.Hits.ToArray() ?? new IReadOnlyList<(int Shift, uint Crc)>[windows.Count];
        Parallel.For(0, windows.Count, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 6) }, i =>
        {
            if (before is not null && only?.Contains(i) != true) return;
            (crcs[i], hits[i]) = Slide(audio, windows[i].First, windows[i].End, entries.Select(e => e.TrackCrcs[i]).ToHashSet(), cancel);
        });

        // Where each entry matches: at each shift, which tracks.
        var pressings = entries
            .SelectMany(e => Enumerable.Range(0, windows.Count).SelectMany(i => hits[i].Where(h => h.Crc == e.TrackCrcs[i]).Select(h => (h.Shift, Track: i)))
                .GroupBy(h => h.Shift).Select(g => new Pressing(e, g.Key, [.. g.Select(h => h.Track).Order()])))
            .OrderByDescending(p => p.Tracks.Count).ThenByDescending(p => p.Entry.Confidence).ThenBy(p => Math.Abs(p.Shift)).ToList();
        var tracks = new List<TrackCheck>();
        for (var i = 0; i < windows.Count; i++)
        {
            var best = pressings.Where(p => p.Tracks.Contains(i)).GroupBy(p => p.Shift)
                .Select(g => (Shift: g.Key, Confidence: g.Sum(p => p.Entry.Confidence))).OrderByDescending(p => p.Confidence).ThenBy(p => Math.Abs(p.Shift)).FirstOrDefault();
            tracks.Add(new TrackCheck(windows[i].Number, best.Shift == 0 ? crcs[i] : hits[i].First(h => h.Shift == best.Shift).Crc, best.Confidence, best.Shift) { OwnCrc = crcs[i] });
        }
        var whole = pressings.Where(p => p.Tracks.Count == windows.Count).GroupBy(p => p.Shift).Select(g => g.Sum(p => p.Entry.Confidence)).DefaultIfEmpty(0).Max();
        return new DiscCheck(0, tracks, DiscCrc(audio, windows, crcs), whole) { Pressings = pressings, Hits = hits, Whole = Covered(windows, pressings) };
    }

    /// <summary>
    /// Whether the ranges that matched leave nothing of the disc out between them. Tracks that match at different shifts
    /// can leave a few samples between two of them that neither's CRC takes in; at the disc's ends CTDB takes in less
    /// anyway.
    /// </summary>
    private static bool Covered(List<(int Number, long First, long End)> windows, List<Pressing> pressings)
    {
        var ranges = pressings.SelectMany(p => p.Tracks.Select(i => (First: windows[i].First + p.Shift, End: windows[i].End + p.Shift))).Distinct().OrderBy(r => r.First).ToList();
        for (var i = 0; i < windows.Count; i++)
        {
            var at = windows[i].First + (i == 0 ? Stride : 0);
            var end = windows[i].End - (i == windows.Count - 1 ? Stride : 0);
            foreach (var range in ranges)
            {
                if (range.First > at || at >= end) break;
                at = Math.Max(at, range.End);
            }
            if (at < end) return false;
        }
        return true;
    }

    /// <summary>The disc's CRC, put together from its tracks' where they follow on from one another.</summary>
    private static uint DiscCrc(IDiscAudio audio, List<(int Number, long First, long End)> windows, uint[] crcs)
    {
        for (var i = 1; i < windows.Count; i++)
            if (windows[i].First != windows[i - 1].End) return Crc(audio, DiscWindow(audio.Layout).First, DiscWindow(audio.Layout).End);
        var crc = crcs.Length == 0 ? 0 : crcs[0];
        for (var i = 1; i < windows.Count; i++) crc = Crc32.Combine(crc, crcs[i], (windows[i].End - windows[i].First) * 4);
        return crc;
    }

    /// <summary>A range's CRC where it is, and every shift at which it's one of those wanted.</summary>
    private static (uint Own, List<(int Shift, uint Crc)> Hits) Slide(IDiscAudio audio, long first, long end, HashSet<uint> wanted, CancellationToken cancel)
    {
        const int Range = ShiftRange;
        var length = end - first;
        if (length <= 0) return (0, []);
        // The window starts at -range; its front and end move along as two streams.
        var leaving = new SampleStream(audio, first - Range);
        var coming = new SampleStream(audio, end - Range);
        var sliding = InitialWindow(audio, first - Range, length, cancel);
        var found = new List<(int, uint)>();
        uint own = 0;
        for (var shift = -Range; ; shift++)
        {
            var crc = sliding.Value;
            if (shift == 0) own = crc;
            if (wanted.Contains(crc)) found.Add((shift, crc));
            if (shift == Range) return (own, found);
            sliding.Slide(leaving.Next(), coming.Next());
        }
    }

    /// <summary>The sliding CRC at its first place, its register worked out as the window streams past.</summary>
    private static Crc32.Sliding InitialWindow(IDiscAudio audio, long first, long length, CancellationToken cancel)
    {
        var buffer = new byte[1 << 20];
        uint linear = 0;
        for (long at = 0; at < length; at += buffer.Length / 4)
        {
            cancel.ThrowIfCancellationRequested();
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
