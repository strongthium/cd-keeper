using System.Diagnostics;
using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.Reading;

/// <summary>How a sector was read.</summary>
public enum SectorState : byte
{
    /// <summary>Not read yet, or not part of the audio (a data track).</summary>
    NotRead,
    /// <summary>Read once, with no C2 error: a checksum against other people's copies says whether it's right.</summary>
    Read,
    /// <summary>Read twice the same, with no C2 error (secure reading).</summary>
    Secure,
    /// <summary>Read wrong at first (a C2 error, or two reads that differed, or not read at all), then the same twice.</summary>
    Fixed,
    /// <summary>To be read again: a C2 error, or two reads that differed.</summary>
    Suspect,
    /// <summary>The drive couldn't read it: to be read again.</summary>
    Unreadable,
    /// <summary>Never read the same twice before the tries or the time ran out: the read given most often is kept, or
    /// silence when it never read at all.</summary>
    Unverified,
    /// <summary>Past where the drive reads (before the disc's first sector, or after its last), needed only for its read
    /// offset: silence.</summary>
    Outside,
}

/// <summary>How a disc is read.</summary>
public sealed record ReadOptions
{
    /// <summary>The drive's read offset correction, in samples, as AccurateRip lists drives'.</summary>
    public int ReadOffset { get; init; }

    /// <summary>Read every sector twice and compare: when the read can't be checked against other people's copies.</summary>
    public bool Secure { get; init; }

    /// <summary>How many times a suspect sector is read again before it's given up on.</summary>
    public int RereadLimit { get; init; } = 16;

    /// <summary>How long reading suspect sectors again may take on one disc.</summary>
    public TimeSpan RereadTime { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>How a read is going: the stage, the sectors done of how many, and the speed (1 is the 75 sectors a second
/// a CD plays at).</summary>
public readonly record struct ReadProgress(string Stage, long Done, long Total, double Speed);

/// <summary>
/// A disc read: its audio as the drive gave it, how each sector was read, and the codes its sub-channel carried. The
/// audio is taken out corrected for the drive's read offset (<see cref="Samples"/>).
/// </summary>
public sealed class DiscRip : IDisposable
{
    internal DiscRip(DiscInfo disc, AudioStore audio, SectorState[] states, int offset, List<(int First, int End)> ranges)
    {
        Disc = disc;
        Audio = audio;
        States = states;
        ReadOffset = offset;
        Ranges = ranges;
    }

    public DiscInfo Disc { get; }
    internal AudioStore Audio { get; }
    internal SectorState[] States { get; }
    /// <summary>The read offset the audio is corrected by: the one read with, until checking finds the drive's own.</summary>
    public int ReadOffset { get; internal set; }
    /// <summary>What's known of the drive's own read offset, once the disc was checked: for the log.</summary>
    public DriveOffset? DriveOffset { get; set; }
    public SubChannelCodes Codes { get; } = new();

    /// <summary>The drive's sectors read, as ranges of the first and the one after the last.</summary>
    public IReadOnlyList<(int First, int End)> Ranges { get; }

    /// <summary>Whether every sector was read twice and compared.</summary>
    public bool ReadTwice { get; internal set; }

    /// <summary>How fast the first pass went, as times the speed a CD plays at.</summary>
    public double Speed { get; internal set; }

    public TimeSpan Elapsed { get; internal set; }

    /// <summary>How many sectors were read again, all tries together.</summary>
    public int Rereads { get; internal set; }

    public SectorState State(int sector) => sector >= 0 && sector < States.Length ? States[sector] : SectorState.Outside;

    /// <summary>The drive's sectors that never read the same twice.</summary>
    public IReadOnlyList<int> Unverified => [.. Enumerable.Range(0, States.Length).Where(s => States[s] == SectorState.Unverified)];

    /// <summary>The disc's audio from sample <paramref name="first"/> (sample 0 starts sector 0), corrected for the read
    /// offset: 4 bytes a sample, left and right.</summary>
    public void Samples(long first, Span<byte> into) => Audio.Samples(first, into, ReadOffset);

    public void Dispose() => Audio.Dispose();
}

/// <summary>
/// Reads a disc's audio: once through at the drive's fastest, with C2 error bits and the Q sub-channel in the same reads;
/// again, and compared, when the read is to be secure; then only the sectors that looked wrong, each fresh from the disc
/// until two reads agree.
/// </summary>
public static class DiscRipper
{
    /// <summary>How much of each track's start and end is read with the Q sub-channel: five seconds.</summary>
    public const int QWindow = 5 * Cd.SectorsPerSecond;

    /// <summary>How many sectors at the end of each range are read one at a time: more than two reads' worth.</summary>
    public const int EndSingles = 2 * 64;

    public static DiscRip Read(ICdDrive drive, DiscInfo disc, ReadOptions options, string? workFile = null,
        IProgress<ReadProgress>? progress = null, CancellationToken cancel = default)
    {
        var watch = Stopwatch.StartNew();
        var ranges = Ranges(disc.Layout, options.ReadOffset, out var audioRanges);
        var end = ranges.Count == 0 ? 0 : ranges.Max(r => r.End);
        var states = new SectorState[end];
        var rip = new DiscRip(disc, new AudioStore(end, workFile), states, options.ReadOffset, ranges);
        try
        {
            try
            {
                drive.SetSpeed(null);
            }
            catch (IOException)
            {
                // Some drives won't be told: they read at the speed they choose.
            }

            var total = ranges.Sum(r => (long)(r.End - r.First));
            var first = Stopwatch.StartNew();
            Pass(drive, rip, ranges, audioRanges, compare: false, "Reading", total, progress, cancel);
            rip.Speed = total / Math.Max(first.Elapsed.TotalSeconds, 0.001) / Cd.SectorsPerSecond;
            if (options.Secure)
            {
                Pass(drive, rip, ranges, audioRanges, compare: true, "Reading again to compare", total, progress, cancel);
                rip.ReadTwice = true;
            }
            var suspects = Enumerable.Range(0, end).Where(s => states[s] is SectorState.Suspect or SectorState.Unreadable).ToList();
            Reread(drive, rip, suspects, options, progress, cancel);
            rip.Elapsed = watch.Elapsed;
            return rip;
        }
        catch
        {
            rip.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Makes a read secure after it was made: every sector read a second time and compared, and those that differ read
    /// again until two reads agree. For a disc CTDB doesn't have, or couldn't be asked about.
    /// </summary>
    public static void MakeSecure(ICdDrive drive, DiscRip rip, ReadOptions options, IProgress<ReadProgress>? progress = null, CancellationToken cancel = default)
    {
        foreach (var (first, end) in rip.Ranges) ReadAgain(drive, rip, first, end, options, progress, cancel);
        rip.ReadTwice = true;
    }

    /// <summary>
    /// Reads sectors a second time in order, as a secure read does, and reads again, fresh, those that came out
    /// differently, until two reads agree: for a track whose checksum didn't match, where the drive gave no sign of what
    /// it read wrong. Returns how many sectors were read differently the second time.
    /// </summary>
    public static int ReadAgain(ICdDrive drive, DiscRip rip, int first, int end, ReadOptions options,
        IProgress<ReadProgress>? progress = null, CancellationToken cancel = default)
    {
        first = Math.Max(0, first);
        end = Math.Min(end, rip.States.Length);
        if (end <= first) return 0;
        var audioRanges = rip.Ranges.ToList();
        for (var s = first; s < end; s++)
            if (rip.States[s] is SectorState.Secure or SectorState.Fixed) rip.States[s] = SectorState.Read;
        Pass(drive, rip, [(first, end)], audioRanges, compare: true, "Reading again to compare", end - first, progress, cancel);
        var suspects = Enumerable.Range(first, end - first).Where(s => rip.States[s] is SectorState.Suspect or SectorState.Unreadable).ToList();
        Reread(drive, rip, suspects, options, progress, cancel);
        return suspects.Count;
    }

    /// <summary>
    /// Reads sectors again, each fresh from the disc, until two reads agree with no C2 error, for at most the options'
    /// tries and time: those that looked wrong while reading, or those of a track whose checksum didn't match. Returns
    /// how many came out the same twice.
    /// </summary>
    public static int Reread(ICdDrive drive, DiscRip rip, IEnumerable<int> sectors, ReadOptions options,
        IProgress<ReadProgress>? progress = null, CancellationToken cancel = default)
    {
        var list = sectors.Where(s => s >= 0 && s < rip.States.Length && rip.States[s] != SectorState.Outside).Distinct().Order().ToList();
        if (list.Count == 0) return 0;
        var watch = Stopwatch.StartNew();
        var audio = new byte[Cd.SectorBytes];
        var c2 = new byte[Cd.C2Bytes];
        var fixedCount = 0;
        for (var i = 0; i < list.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var sector = list[i];
            progress?.Report(new ReadProgress("Reading damaged parts again", i, list.Count, 0));
            var reads = new List<(byte[] Audio, int Count)>();
            var agreed = false;
            for (var tries = 0; tries < options.RereadLimit && watch.Elapsed < options.RereadTime; tries++)
            {
                cancel.ThrowIfCancellationRequested();
                rip.Rereads++;
                try
                {
                    drive.Read(sector, 1, audio, c2, fresh: true);
                }
                catch (DriveReadException)
                {
                    continue;
                }
                if (c2.AsSpan().ContainsAnyExcept((byte)0)) continue;
                var at = reads.FindIndex(r => r.Audio.AsSpan().SequenceEqual(audio));
                if (at < 0)
                {
                    reads.Add((audio.ToArray(), 1));
                    continue;
                }
                reads[at] = (reads[at].Audio, reads[at].Count + 1);
                rip.Audio.Write(sector, audio);
                rip.States[sector] = SectorState.Fixed;
                fixedCount++;
                agreed = true;
                break;
            }
            if (agreed) continue;
            // Never the same twice: the read given most often, or what was read first when none read clean.
            if (reads.Count > 0) rip.Audio.Write(sector, reads.OrderByDescending(r => r.Count).First().Audio);
            else if (rip.States[sector] == SectorState.Unreadable) rip.Audio.Write(sector, new byte[Cd.SectorBytes]);
            rip.States[sector] = SectorState.Unverified;
        }
        progress?.Report(new ReadProgress("Reading damaged parts again", list.Count, list.Count, 0));
        return fixedCount;
    }

    /// <summary>
    /// The drive's sectors to read: every audio track's (and the hidden audio before track 1, when the disc has some),
    /// and as many more at either end as the read offset needs, which a drive may or may not read.
    /// </summary>
    internal static List<(int First, int End)> Ranges(DiscLayout layout, int offset, out List<(int First, int End)> audio)
    {
        audio = [];
        for (var i = 0; i < layout.Tracks.Count; i++)
        {
            if (!layout.Tracks[i].Audio) continue;
            var start = i == 0 ? 0 : layout.Tracks[i].Start;
            var finish = layout.End(i);
            if (audio.Count > 0 && audio[^1].End == start) audio[^1] = (audio[^1].First, finish);
            else audio.Add((start, finish));
        }
        // The disc's sample n is the drive's n + offset: a positive offset needs sectors after each range, a negative one before.
        var before = offset < 0 ? (-offset + Cd.SamplesPerSector - 1) / Cd.SamplesPerSector : 0;
        var after = offset > 0 ? (offset + Cd.SamplesPerSector - 1) / Cd.SamplesPerSector : 0;
        var all = new List<(int First, int End)>();
        foreach (var (first, end) in audio)
        {
            var from = Math.Max(0, first - before);
            var to = Math.Min(layout.LeadOut, end + after);
            if (all.Count > 0 && all[^1].End >= from) all[^1] = (all[^1].First, Math.Max(all[^1].End, to));
            else all.Add((from, to));
        }
        return all;
    }

    private static void Pass(ICdDrive drive, DiscRip rip, List<(int First, int End)> ranges, List<(int First, int End)> audioRanges, bool compare,
        string stage, long total, IProgress<ReadProgress>? progress, CancellationToken cancel)
    {
        var most = drive.MaxSectorsPerRead;
        var audio = new byte[most * Cd.SectorBytes];
        var c2 = new byte[most * Cd.C2Bytes];
        var q = new byte[most * SubChannel.Bytes];
        var stored = new byte[Cd.SectorBytes];
        long done = 0;
        var watch = Stopwatch.StartNew();
        bool InAudio(int sector) => audioRanges.Any(r => sector >= r.First && sector < r.End);
        // The sub-channel is asked for only at each track's first and last five seconds: where its ISRC is repeated, the
        // catalog number too, and where the next track's pregap (index 0) starts, which is all that's needed from it.
        // (Reading a whole disc on an ASUS SBW-06D2X-U took as long either way: 14.5x average with it only there, 14.4x
        // with it everywhere.) The second pass of a secure read doesn't ask for it.
        var windows = new List<(int First, int End)>();
        if (!compare)
            for (var t = 0; t < rip.Disc.Layout.Tracks.Count; t++)
            {
                if (!rip.Disc.Layout.Tracks[t].Audio) continue;
                var (start, finish) = (rip.Disc.Layout.Tracks[t].Start, rip.Disc.Layout.End(t));
                windows.Add((start, Math.Min(finish, start + QWindow)));
                windows.Add((Math.Max(start, finish - QWindow), finish));
            }
        bool WantsQ(int sector, int count) => windows.Any(w => sector < w.End && sector + count > w.First);

        void Take(int sector, ReadOnlySpan<byte> sectorAudio, ReadOnlySpan<byte> sectorC2, ReadOnlySpan<byte> sectorQ)
        {
            var bad = sectorC2.ContainsAnyExcept((byte)0);
            if (!sectorQ.IsEmpty) rip.Codes.Add(sectorQ, sector);
            if (!compare)
            {
                rip.Audio.Write(sector, sectorAudio);
                rip.States[sector] = bad ? SectorState.Suspect : SectorState.Read;
                return;
            }
            var state = rip.States[sector];
            if (state is not (SectorState.Read or SectorState.Suspect)) return;
            if (state == SectorState.Suspect) return;
            rip.Audio.Read(sector, stored);
            rip.States[sector] = !bad && sectorAudio.SequenceEqual(stored) ? SectorState.Secure : SectorState.Suspect;
        }

        void Missing(int sector)
        {
            // A sector outside the audio, wanted only for the read offset, that the drive won't read is silence.
            if (!InAudio(sector)) rip.States[sector] = SectorState.Outside;
            else if (!compare || rip.States[sector] == SectorState.Read) rip.States[sector] = SectorState.Unreadable;
        }

        foreach (var (first, end) in ranges)
        {
            // The last stretch of each range is read a sector at a time: an ASUS SBW-06D2X-U sends a read that runs up to
            // the disc's last sector wrong (each sector of it, mostly with no C2 error), and a single sector right.
            var singlesFrom = Math.Max(first, end - EndSingles);
            for (var sector = first; sector < end; sector += sector < singlesFrom ? Math.Min(most, singlesFrom - sector) : 1)
            {
                cancel.ThrowIfCancellationRequested();
                var count = sector < singlesFrom ? Math.Min(most, singlesFrom - sector) : 1;
                try
                {
                    var withQ = WantsQ(sector, count);
                    drive.Read(sector, count, audio, c2, withQ ? q : default);
                    for (var i = 0; i < count; i++)
                        Take(sector + i, audio.AsSpan(i * Cd.SectorBytes, Cd.SectorBytes), c2.AsSpan(i * Cd.C2Bytes, Cd.C2Bytes), withQ ? q.AsSpan(i * SubChannel.Bytes, SubChannel.Bytes) : default);
                }
                catch (DriveReadException)
                {
                    // One bad sector fails the whole read: each is read on its own to find which.
                    for (var i = 0; i < count; i++)
                    {
                        try
                        {
                            var oneQ = WantsQ(sector + i, 1);
                            drive.Read(sector + i, 1, audio, c2, oneQ ? q : default);
                            Take(sector + i, audio.AsSpan(0, Cd.SectorBytes), c2.AsSpan(0, Cd.C2Bytes), oneQ ? q.AsSpan(0, SubChannel.Bytes) : default);
                        }
                        catch (DriveReadException)
                        {
                            Missing(sector + i);
                        }
                    }
                }
                done += count;
                progress?.Report(new ReadProgress(stage, done, total, done / Math.Max(watch.Elapsed.TotalSeconds, 0.001) / Cd.SectorsPerSecond));
            }
        }
    }
}
