using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Reading;

namespace Strongthium.CdKeeper.Checking;

/// <summary>How a read was checked: what CTDB said, how the disc compared, the read offset that made it match if the one
/// it was read with didn't, and the tracks read again.</summary>
public sealed record Verification(CtdbLookup Lookup, DiscCheck? Check, int? FoundOffset, IReadOnlyList<int> TracksReadAgain)
{
    /// <summary>The read offsets at which the disc matches CTDB: what it says of the drive's own.</summary>
    public IReadOnlyList<int> Offsets { get; init; } = [];

    /// <summary>Every track matched people's reads in CTDB.</summary>
    public bool Accurate => Check?.Accurate == true;

    /// <summary>CTDB couldn't say: the read is to be made secure instead (every sector read twice).</summary>
    public bool NeedsSecureRead => Lookup.Answer != CtdbAnswer.Found;
}

/// <summary>
/// Checks a read against CTDB, once the drive has read the disc: looks the disc up; compares each track; when no track
/// matches at the read's offset, looks for the offset that makes them match (the drive's own, or another pressing's);
/// reads again, and compares, each track that still doesn't match, then checks again.
/// </summary>
public static class DiscVerifier
{
    /// <param name="learn">The drive's read offset isn't known: every offset the disc matches at is looked for, even when it
    /// matches as read.</param>
    public static async Task<Verification> VerifyAsync(ICdDrive drive, DiscRip rip, CtdbClient ctdb, ReadOptions options,
        IProgress<ReadProgress>? progress = null, CancellationToken cancel = default, bool learn = false)
    {
        var lookup = await ctdb.LookupAsync(rip.Disc.Layout, cancel);
        if (lookup.Answer != CtdbAnswer.Found) return new Verification(lookup, null, null, []);
        var audio = new RipAudio(rip);
        var check = CtdbCheck.Check(audio, lookup.Entries);
        int? foundOffset = null;
        var matches = check.Tracks.Any(t => t.Accurate);
        List<int> offsets = matches ? [rip.ReadOffset] : [];
        if (!matches || learn)
        {
            var shifts = CtdbCheck.FindShifts(audio, lookup.Entries);
            offsets = [.. offsets.Union(shifts.Select(s => rip.ReadOffset + s.Shift))];
            if (!matches && shifts.Count > 0)
            {
                // The read offset was wrong (or not known yet), or this is another pressing: the disc is kept as it matches
                // CTDB. Whether it's the drive's own offset takes more discs than one to say.
                rip.ReadOffset += shifts[0].Shift;
                foundOffset = rip.ReadOffset;
                check = CtdbCheck.Check(audio, lookup.Entries);
            }
        }

        var readAgain = new List<int>();
        if (check.Tracks.Any(t => t.Accurate))
        {
            // Some tracks match, so the offset is right: the others were read wrong, or are another pressing's.
            var windows = CtdbCheck.Windows(rip.Disc.Layout);
            for (var i = 0; i < check.Tracks.Count; i++)
            {
                if (check.Tracks[i].Accurate) continue;
                cancel.ThrowIfCancellationRequested();
                var (number, first, end) = windows[i];
                var (fromSector, toSector) = Sectors(first, end, rip.ReadOffset);
                DiscRipper.ReadAgain(drive, rip, fromSector, toSector, options, progress, cancel);
                readAgain.Add(number);
            }
            if (readAgain.Count > 0) check = CtdbCheck.Check(audio, lookup.Entries);
        }
        return new Verification(lookup, check, foundOffset, readAgain) { Offsets = offsets };
    }

    /// <summary>The drive's sectors holding a range of the disc's samples, read with this offset.</summary>
    public static (int First, int End) Sectors(long first, long end, int offset) =>
        ((int)Math.Floor((first + offset) / (double)Cd.SamplesPerSector), (int)Math.Ceiling((end + offset) / (double)Cd.SamplesPerSector));
}
