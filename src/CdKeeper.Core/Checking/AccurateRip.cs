using System.Buffers.Binary;
using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.Checking;

/// <summary>A pressing's checksum for one track in AccurateRip's file, and how many people's reads gave it.</summary>
public readonly record struct AccurateRipEntry(int Track, int Confidence, uint Crc, uint Frame450);

/// <summary>A track's two AccurateRip checksums: the first version, and the second, which counts every sample.</summary>
public readonly record struct AccurateRipCrcs(uint V1, uint V2);

/// <summary>
/// AccurateRip: its disc IDs, the address of a disc's file, the file's layout, and the checksums it keeps for each
/// track. Switched off in CD Keeper until AccurateRip has agreed to it asking.
/// </summary>
public static class AccurateRip
{
    /// <summary>The disc's three IDs: the starts of its audio tracks and its lead-out added up (sectors from the first
    /// track's start), the same weighted by track number, and the freedb ID.</summary>
    public static (int Tracks, uint Id1, uint Id2, string Freedb) Ids(DiscLayout layout)
    {
        uint sum = 0, weighted = 0;
        var n = 0;
        foreach (var track in layout.AudioTracks)
        {
            n++;
            var start = (uint)Math.Max(track.Start, 0);
            sum += start;
            weighted += Math.Max(start, 1u) * (uint)n;
        }
        // The lead-out is the disc's own: on an Enhanced CD, after its data track.
        var leadOut = (uint)Math.Max(layout.LeadOut, 0);
        return (n, sum + leadOut, weighted + Math.Max(leadOut, 1u) * (uint)(n + 1), DiscIds.Freedb(layout));
    }

    /// <summary>The disc's file: under three folders named after the last three hex digits of its first ID, last first.</summary>
    public static string Url(DiscLayout layout)
    {
        var (n, id1, id2, freedb) = Ids(layout);
        var hex = id1.ToString("x8");
        return $"https://www.accuraterip.com/accuraterip/{hex[7]}/{hex[6]}/{hex[5]}/dBAR-{n:000}-{hex}-{id2:x8}-{freedb}.bin";
    }

    /// <summary>
    /// Reads a disc's file: one part for each set of reads AccurateRip keeps (pressings), each a 13-byte header (the
    /// track count and the three IDs, little-endian) and nine bytes a track (how many reads gave it, its checksum, and
    /// the checksum of its 450th frame). Parts for another disc, and checksums of 0, are left out.
    /// </summary>
    public static List<AccurateRipEntry> Read(ReadOnlySpan<byte> file, DiscLayout layout)
    {
        var (n, id1, id2, freedb) = Ids(layout);
        var cddb = Convert.ToUInt32(freedb, 16);
        var entries = new List<AccurateRipEntry>();
        var part = 13 + 9 * n;
        for (var at = 0; at + 13 <= file.Length; at += 13 + 9 * file[at])
        {
            var tracks = file[at];
            if (at + 13 + 9 * tracks > file.Length) break;
            var same = tracks == n && BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 1)..]) == id1
                && BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 5)..]) == id2 && BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 9)..]) == cddb;
            if (!same || part != 13 + 9 * tracks) continue;
            for (var t = 0; t < tracks; t++)
            {
                var entry = file.Slice(at + 13 + 9 * t, 9);
                var crc = BinaryPrimitives.ReadUInt32LittleEndian(entry[1..]);
                if (entry[0] == 0 || crc == 0) continue;
                entries.Add(new AccurateRipEntry(t + 1, entry[0], crc, BinaryPrimitives.ReadUInt32LittleEndian(entry[5..])));
            }
        }
        return entries;
    }

    /// <summary>The samples AccurateRip leaves out at the start of the first track and at the end of the last: five
    /// sectors' worth, less one at the start, so drives that can't read before the first sector or past the last still
    /// agree.</summary>
    public const int SkippedFirst = 5 * Cd.SamplesPerSector - 1, SkippedLast = 5 * Cd.SamplesPerSector;

    /// <summary>
    /// A track's checksums: each sample, as a 32-bit number (left in the low half, right in the high), times its place in
    /// the track counting from 1, added up. The first version keeps the low 32 bits of each product; the second adds the
    /// high 32 bits in too, so no sample is ever counted as nothing.
    /// </summary>
    public static AccurateRipCrcs Track(IDiscAudio audio, long first, long end, bool firstTrack, bool lastTrack, int shift = 0)
    {
        uint v1 = 0, v2 = 0;
        var length = end - first;
        var from = firstTrack ? SkippedFirst + 1 : 1;
        var to = lastTrack ? length - SkippedLast : length;
        var buffer = new byte[Cd.SamplesPerSector * 4 * 64];
        for (long at = 0; at < length; at += buffer.Length / 4)
        {
            var count = (int)Math.Min(buffer.Length / 4, length - at);
            audio.Read(first + at, buffer.AsSpan(0, count * 4), shift);
            for (var i = 0; i < count; i++)
            {
                var place = at + i + 1;
                if (place < from || place > to) continue;
                var sample = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(i * 4));
                var product = (ulong)place * sample;
                v1 += (uint)product;
                v2 += (uint)product + (uint)(product >> 32);
            }
        }
        return new AccurateRipCrcs(v1, v2);
    }
}
