using System.Text.Json.Serialization;

namespace Strongthium.CdKeeper.Drives;

/// <summary>Where a drive's read offset comes from.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OffsetSource>))]
public enum OffsetSource
{
    /// <summary>Nowhere yet: the list of drives doesn't have the model.</summary>
    NotKnown,
    /// <summary>Nowhere yet: the list has the model without an offset, because its drives differ.</summary>
    Purged,
    /// <summary>The list has it for the model.</summary>
    Listed,
    /// <summary>Three discs agreed on it.</summary>
    Learned,
    /// <summary>Typed in Settings.</summary>
    Typed,
}

/// <summary>A disc CTDB has, read in a drive whose offset isn't settled: every read offset at which it matches CTDB (a
/// disc pressed more than once, a few samples apart, matches at more than one).</summary>
public sealed class KeyDisc
{
    public string DiscId { get; set; } = "";
    public List<int> Offsets { get; set; } = [];
}

/// <summary>
/// A drive's read offset: where it comes from, and what it is, or null while it's being learned; then
/// <paramref name="Discs"/> is how many discs agree so far, and <paramref name="Guess"/> what they say, to read with
/// meanwhile.
/// </summary>
public sealed record DriveOffset(OffsetSource Source, int? Samples, int Guess, int Discs)
{
    public bool Known => Samples is not null;

    /// <summary>What to read the next disc with.</summary>
    public int Use => Samples ?? Guess;

    /// <summary>Where it comes from, in a few words, for the log.</summary>
    public string From => Source switch
    {
        OffsetSource.Listed => "from the list of drives",
        OffsetSource.Learned => $"learned from {DriveOffsets.DiscsNeeded} discs",
        OffsetSource.Typed => "typed in Settings",
        _ => $"not known yet ({Discs} of {DriveOffsets.DiscsNeeded} discs agree)",
    };
}

/// <summary>
/// Drives' read offsets. A model <see cref="OffsetList"/> has none for, or whose offset was purged because its drives
/// differ, is calibrated as AccurateRip asks: three discs that other people have read too must agree on it. One isn't enough, as a
/// disc may be a pressing whose audio starts a few samples from the one CTDB has.
/// </summary>
public static class DriveOffsets
{
    /// <summary>How many different discs have to agree on a drive's offset.</summary>
    public const int DiscsNeeded = 3;

    // Drives that don't agree with themselves would otherwise add a disc for ever.
    private const int MostDiscs = 12;

    /// <summary>A drive's offset, from the list and its own settings.</summary>
    public static DriveOffset Of(OffsetList list, string name, string? serial, DriveSettings? own)
    {
        if (own is { ReadOffset: { } settled, OffsetSource: OffsetSource.Typed or OffsetSource.Learned })
            return new DriveOffset(own.OffsetSource.Value, settled, settled, 0);
        var found = list.Find(name, serial);
        var listed = found?.Samples;
        // An offset kept with no word of where it came from is version 1.0.0.10's: typed, or found with a single disc. It's
        // read with, but where it isn't the list's it has to be learned like any other.
        if (listed is { } samples && (own?.ReadOffset is null || own.ReadOffset == samples)) return new DriveOffset(found!.Value.Own ? OffsetSource.Learned : OffsetSource.Listed, samples, samples, 0);
        var (guess, discs) = Best(own?.KeyDiscs ?? []) is { } best ? (best.Offset, best.Discs) : (own?.ReadOffset ?? listed ?? 0, 0);
        return new DriveOffset(found is not null && listed is null ? OffsetSource.Purged : OffsetSource.NotKnown, null, guess, discs);
    }

    /// <summary>
    /// Takes in a disc CTDB has, which matched it at these read offsets. Once three discs agree on one, more than on any
    /// other, it's the drive's. That holds for a drive on the list too, when three discs in a row say it isn't the
    /// list's; a disc that agrees with the list starts that count again. An offset typed or learned stays. Returns
    /// whether anything changed.
    /// </summary>
    public static bool Learn(OffsetList list, string name, string? serial, DriveSettings own, string discId, IReadOnlyCollection<int> offsets)
    {
        var now = Of(list, name, serial, own);
        if (offsets.Count == 0 || now.Source is OffsetSource.Typed or OffsetSource.Learned) return false;
        if (now.Samples is { } listed && offsets.Contains(listed))
        {
            if (own.KeyDiscs.Count == 0) return false;
            own.KeyDiscs = [];
            return true;
        }
        // A new list each time, as the window may be reading the old one.
        own.KeyDiscs = [.. own.KeyDiscs.Where(d => d.DiscId != discId).TakeLast(MostDiscs - 1), new KeyDisc { DiscId = discId, Offsets = [.. offsets] }];
        if (Best(own.KeyDiscs) is { Discs: >= DiscsNeeded, Alone: true } best)
        {
            own.ReadOffset = best.Offset;
            own.OffsetSource = OffsetSource.Learned;
            own.KeyDiscs = [];
        }
        return true;
    }

    /// <summary>The offset the most discs match at (of several, the one the latest disc has), how many do, and whether
    /// it's the only one with as many.</summary>
    private static (int Offset, int Discs, bool Alone)? Best(List<KeyDisc> discs)
    {
        var counts = Enumerable.Reverse(discs).SelectMany(d => d.Offsets.Distinct()).GroupBy(o => o).Select(g => (Offset: g.Key, Discs: g.Count())).ToList();
        if (counts.Count == 0) return null;
        var best = counts.MaxBy(c => c.Discs);
        return (best.Offset, best.Discs, counts.Count(c => c.Discs == best.Discs) == 1);
    }
}
