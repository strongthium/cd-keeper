using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Reading;

namespace Strongthium.CdKeeper.Checking;

/// <summary>How a read was checked: what CTDB said, how the disc compared, the read offset that made it match if the one
/// it was read with didn't, and the tracks read again.</summary>
public sealed record Verification(CtdbLookup Lookup, DiscCheck? Check, int? FoundOffset, IReadOnlyList<int> TracksReadAgain)
{
    /// <summary>The read offsets at which the disc matches CTDB: what it says of the drive's own.</summary>
    public IReadOnlyList<int> Offsets { get; init; } = [];

    /// <summary>The tracks put right with CTDB's repair data, and how many samples of each were wrong.</summary>
    public IReadOnlyDictionary<int, int> Repaired { get; init; } = new Dictionary<int, int>();

    /// <summary>Every track matched people's reads in CTDB.</summary>
    public bool Accurate => Check?.Accurate == true;

    /// <summary>CTDB has the disc, but no pressing of it that any track of this one is on.</summary>
    public bool AnotherPressing => Lookup.Answer == CtdbAnswer.Found && Check?.Tracks.Any(t => t.Accurate) == false;

    /// <summary>CTDB couldn't say: the read is to be made secure instead (every sector read twice).</summary>
    public bool NeedsSecureRead => Lookup.Answer != CtdbAnswer.Found || AnotherPressing;
}

/// <summary>
/// Checks a read against CTDB, once the drive has read the disc through: looks the disc up, and compares each track with
/// every pressing CTDB has. A track that matches is right, whatever the drive said of its sectors, and is left alone.
/// Only what doesn't match is worked on, the quickest way first: put right with CTDB's repair data, which takes the
/// drive no time; the sectors the drive had trouble with read again, slowly; the whole track read again and compared;
/// and the repair data once more, on what's left.
/// </summary>
public static class DiscVerifier
{
    /// <summary>How many people's reads an entry needs for the audio to be put right by it: one person's could be the
    /// one that's wrong.</summary>
    public const int RepairConfidence = 2;

    /// <param name="learn">The drive's read offset isn't known: when no track matches as read, the disc is kept at the
    /// offset where it does. With a known one it's kept as the drive's offset has it, and another pressing's place is
    /// only said.</param>
    public static async Task<Verification> VerifyAsync(ICdDrive drive, DiscRip rip, CtdbClient ctdb, ReadOptions options,
        IProgress<ReadProgress>? progress = null, CancellationToken cancel = default, bool learn = false)
    {
        var lookup = await ctdb.LookupAsync(rip.Disc.Layout, cancel);
        if (lookup.Answer != CtdbAnswer.Found) return new Verification(lookup, null, null, []);
        var audio = new RipAudio(rip);
        var entries = lookup.Entries;
        var check = await Task.Run(() => CtdbCheck.Compare(audio, entries, cancel), cancel);

        // The offsets where the disc as a whole matches: half its tracks at least, so a chance likeness isn't one.
        var windows = CtdbCheck.Windows(rip.Disc.Layout);
        List<int> offsets = [.. check.Pressings.Where(p => 2 * p.Tracks.Count >= windows.Count).Select(p => rip.ReadOffset + p.Shift).Distinct()];
        int? foundOffset = null;
        if (learn && check.Pressings.Count > 0 && check.Pressings.All(p => p.Shift != 0))
        {
            // Not known yet, and not what it was read with: the disc is kept as it matches CTDB. Whether that's the drive's
            // own offset takes more discs than one to say.
            foundOffset = rip.ReadOffset += check.Pressings[0].Shift;
            check = await Task.Run(() => CtdbCheck.Compare(audio, entries, cancel), cancel);
        }
        Confirm(rip, check, windows);

        var readAgain = new List<int>();
        var repaired = new Dictionary<int, int>();
        // With no track matching at all, nothing says where the pressing's audio lies, so there's nothing to work towards:
        // the disc is read twice instead, as one CTDB doesn't have.
        if (check.Pressings.Count > 0)
        {
            List<int> Failed() => [.. Enumerable.Range(0, windows.Count).Where(i => !check.Tracks[i].Accurate)];

            async Task RepairAsync()
            {
                foreach (var pressing in check.Pressings.Where(p => p.Entry is { HasParity: true, Confidence: >= RepairConfidence }).Take(2))
                {
                    if (Failed().Count == 0) return;
                    if (await ctdb.RepairDataAsync(pressing.Entry, cancel) is not { } data) continue;
                    progress?.Report(new ReadProgress("Repairing from CTDB", 0, 0, 0));
                    var now = check;
                    var (right, compared) = await Task.Run(() => Put(rip, audio, entries, pressing, data, now, windows, Failed(), cancel), cancel);
                    foreach (var (track, samples) in right) repaired[windows[track].Number] = samples;
                    check = compared;
                }
            }

            async Task CompareAsync(IReadOnlyCollection<int> tracks)
            {
                check = await Task.Run(() => CtdbCheck.Compare(audio, entries, check, tracks, cancel), cancel);
                Confirm(rip, check, windows);
            }

            if (Failed().Count > 0) await RepairAsync();
            // What the drive had trouble with, and no checksum has vouched for since: in the tracks that don't match, and
            // in the first and last moments of the disc, which CTDB doesn't count.
            if (rip.Doubtful is { Count: > 0 } doubtful)
            {
                await Task.Run(() => DiscRipper.Reread(drive, rip, doubtful, options, progress, cancel), cancel);
                if (Failed() is { Count: > 0 } tracks) await CompareAsync(tracks);
            }
            foreach (var i in Failed())
            {
                var (number, first, end) = windows[i];
                var (fromSector, toSector) = Sectors(first, end, rip.ReadOffset);
                await Task.Run(() => DiscRipper.ReadAgain(drive, rip, fromSector, toSector, options, progress, cancel, slowly: true), cancel);
                readAgain.Add(number);
            }
            if (readAgain.Count > 0)
            {
                await CompareAsync(Failed());
                if (Failed().Count > 0) await RepairAsync();
            }
        }
        return new Verification(lookup, check, foundOffset, readAgain) { Offsets = offsets, Repaired = repaired };
    }

    /// <summary>
    /// Works out what's wrong from a pressing's repair data, and puts right the tracks whose CRC is then the pressing's:
    /// only those, and only when it is, so a repair that isn't right changes nothing.
    /// </summary>
    private static (List<(int Track, int Samples)> Right, DiscCheck Check) Put(DiscRip rip, IDiscAudio audio, IReadOnlyList<CtdbEntry> entries, Pressing pressing, byte[] data,
        DiscCheck check, List<(int Number, long First, long End)> windows, List<int> failed, CancellationToken cancel)
    {
        var suspects = rip.Doubtful.Concat(rip.Unverified).Select(s => ((long)s * Cd.SamplesPerSector - rip.ReadOffset, (s + 1L) * Cd.SamplesPerSector - rip.ReadOffset)).ToList();
        var plan = CtdbRepair.Find(audio, data, pressing.Shift, suspects, cancel);
        var right = new List<(int, int)>();
        if (plan.Words.Count == 0) return (right, check);
        var mended = new RepairedAudio(audio, plan.Words);
        foreach (var i in failed)
        {
            var (_, first, end) = windows[i];
            if (CtdbCheck.Crc(mended, first, end, pressing.Shift) != pressing.Entry.TrackCrcs[i]) continue;
            var (from, to) = (2 * (first + pressing.Shift), 2 * (end + pressing.Shift));
            var words = plan.Words.Where(w => w.Key >= from && w.Key < to).ToList();
            rip.Mend(words);
            right.Add((i, words.Select(w => w.Key / 2).Distinct().Count()));
        }
        if (right.Count == 0) return (right, check);
        // A track's range is the pressing's, a little way off the read's own, so its neighbours can have changed too.
        var after = CtdbCheck.Compare(audio, entries, check, [.. failed.Union(right.SelectMany(r => new[] { r.Item1 - 1, r.Item1, r.Item1 + 1 }))], cancel);
        Confirm(rip, after, windows);
        return (right, after);
    }

    /// <summary>Marks the sectors that matching ranges take in whole: a checksum other people have vouches for them.</summary>
    private static void Confirm(DiscRip rip, DiscCheck check, List<(int Number, long First, long End)> windows)
    {
        foreach (var range in check.Pressings.SelectMany(p => p.Tracks.Select(i => (First: windows[i].First + p.Shift, End: windows[i].End + p.Shift))).Distinct())
            rip.Confirm((int)Math.Ceiling((range.First + rip.ReadOffset) / (double)Cd.SamplesPerSector), (int)Math.Floor((range.End + rip.ReadOffset) / (double)Cd.SamplesPerSector));
    }

    /// <summary>The drive's sectors holding a range of the disc's samples, read with this offset.</summary>
    public static (int First, int End) Sectors(long first, long end, int offset) =>
        ((int)Math.Floor((first + offset) / (double)Cd.SamplesPerSector), (int)Math.Ceiling((end + offset) / (double)Cd.SamplesPerSector));
}
