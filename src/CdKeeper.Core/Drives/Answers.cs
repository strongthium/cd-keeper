using System.Buffers.Binary;
using System.Text;

namespace Strongthium.CdKeeper.Drives;

/// <summary>Reading a drive's answers to the MMC commands, apart from asking, so they can be tested with made-up ones.</summary>
public static class Answers
{
    /// <summary>READ TOC format 0, by sector number: a header (length, first and last track) and eight bytes a track,
    /// the last being the lead-out (track AAh). Control bit 4 is a data track, 1 pre-emphasis, 2 copying permitted.</summary>
    public static DiscLayout? Toc(ReadOnlySpan<byte> answer)
    {
        if (answer.Length < 4) return null;
        var length = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(answer) + 2, answer.Length);
        var tracks = new List<TrackEntry>();
        int? leadOut = null;
        for (var at = 4; at + 8 <= length; at += 8)
        {
            var control = answer[at + 1] & 0x0F;
            var number = answer[at + 2];
            var start = BinaryPrimitives.ReadInt32BigEndian(answer[(at + 4)..]);
            if (number == 0xAA)
            {
                leadOut = start;
                continue;
            }
            if (number is < 1 or > 99) continue;
            tracks.Add(new TrackEntry(number, start, Audio: (control & 0x04) == 0, PreEmphasis: (control & 0x01) != 0, CopyPermitted: (control & 0x02) != 0));
        }
        if (leadOut is not { } end || tracks.Count == 0) return null;
        tracks.Sort((a, b) => a.Number.CompareTo(b.Number));
        return new DiscLayout(tracks, end);
    }

    /// <summary>READ SUB-CHANNEL format 2: the disc's catalog number, its barcode (13 digits), when it has one.</summary>
    public static string? CatalogNumber(ReadOnlySpan<byte> answer) => Code(answer, 2, 13);

    /// <summary>READ SUB-CHANNEL format 3: a track's ISRC (12 letters and digits), when it has one.</summary>
    public static string? Isrc(ReadOnlySpan<byte> answer) => Code(answer, 3, 12);

    private static string? Code(ReadOnlySpan<byte> answer, int format, int length)
    {
        // The header (4 bytes), the format, three more, then a byte whose top bit says the code is there.
        if (answer.Length < 9 + length || answer[4] != format || (answer[8] & 0x80) == 0) return null;
        var text = Encoding.ASCII.GetString(answer.Slice(9, length));
        if (!text.All(char.IsAsciiLetterOrDigit)) return null;
        // A drive that has no code to give sometimes gives zeros, which no real one is.
        return text.All(c => c == '0') ? null : text;
    }

    /// <summary>MODE SENSE (10) of page 2Ah: whether the drive sends C2 error bits (byte 5 of the page, bit 4).</summary>
    public static bool C2Supported(ReadOnlySpan<byte> answer)
    {
        if (answer.Length < 8) return false;
        var at = 8 + BinaryPrimitives.ReadUInt16BigEndian(answer[6..]);
        return answer.Length > at + 5 && (answer[at] & 0x3F) == 0x2A && (answer[at + 5] & 0x10) != 0;
    }
}
