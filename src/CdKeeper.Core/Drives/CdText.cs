using System.Text;

namespace Strongthium.CdKeeper.Drives;

/// <summary>
/// A disc's CD-Text, as far as it has any: the album's title and artist, each track's, and the codes some discs carry
/// in it. Only the first block is read, which is the one discs write in English or the language they're in; text in
/// Japanese, Korean or Chinese characters (two bytes each) is left out.
/// </summary>
public sealed record CdTextInfo(
    string? Album,
    string? AlbumArtist,
    IReadOnlyDictionary<int, string> Titles,
    IReadOnlyDictionary<int, string> Artists,
    IReadOnlyDictionary<int, string> Songwriters,
    IReadOnlyDictionary<int, string> Composers,
    string? Genre,
    string? Catalog,
    IReadOnlyDictionary<int, string> Isrcs)
{
    public bool IsEmpty => Album is null && AlbumArtist is null && Titles.Count == 0 && Artists.Count == 0;
}

/// <summary>
/// CD-Text packs (READ TOC format 5): 18 bytes each, a type, a track, a sequence number, where the text is in its
/// block, 12 bytes of text and a CRC. A type's text runs on from pack to pack, each string ending in a zero byte and
/// belonging to the track after the last's; a string that's only a tab means "the same as the one before".
/// </summary>
public static class CdText
{
    public const int PackBytes = 18;

    private const byte Title = 0x80, Performer = 0x81, Songwriter = 0x82, Composer = 0x83, GenreType = 0x87, Codes = 0x8E, SizeInfo = 0x8F;

    /// <summary>Reads the packs, after the answer's four-byte header; packs whose CRC is wrong are left out.</summary>
    public static CdTextInfo? Read(ReadOnlySpan<byte> answer)
    {
        if (answer.Length < 4 + PackBytes) return null;
        var packs = answer[4..];
        var byType = new Dictionary<byte, List<(int Sequence, int Track, byte[] Text)>>();
        var encoding = Encoding.Latin1;
        var doubleByte = false;
        for (var at = 0; at + PackBytes <= packs.Length; at += PackBytes)
        {
            var pack = packs.Slice(at, PackBytes);
            if (!CrcRight(pack)) continue;
            var block = (pack[3] >> 4) & 0x07;
            if (block != 0) continue;
            if ((pack[3] & 0x80) != 0) doubleByte = true;
            var type = pack[0];
            if (type == SizeInfo && pack[1] == 0)
            {
                // The first size pack's first byte is the block's character set: 0 ISO 8859-1, 1 ASCII, 80h and up two-byte sets.
                if (pack[4] >= 0x80) doubleByte = true;
                continue;
            }
            if (!byType.TryGetValue(type, out var list)) byType[type] = list = [];
            list.Add((pack[2], pack[1] & 0x7F, pack.Slice(4, 12).ToArray()));
        }
        if (doubleByte || byType.Count == 0) return null;

        Dictionary<int, string> Strings(byte type)
        {
            var found = new Dictionary<int, string>();
            if (!byType.TryGetValue(type, out var list)) return found;
            list.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));
            var text = list.SelectMany(p => p.Text).ToArray();
            var track = list[0].Track;
            string? before = null;
            var start = 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] != 0) continue;
                // Zeros after the last string fill up its pack: nothing more.
                if (i == start && found.Count > 0 && text.AsSpan(i).IndexOfAnyExcept((byte)0) < 0) break;
                var value = encoding.GetString(text, start, i - start);
                if (value == "\t" && before is not null) value = before;
                value = value.Trim();
                if (value.Length > 0) found[track] = value;
                before = value;
                track++;
                start = i + 1;
            }
            return found;
        }

        var titles = Strings(Title);
        var artists = Strings(Performer);
        var codes = Strings(Codes);
        string? genre = null;
        if (byType.TryGetValue(GenreType, out var genres))
        {
            // Two bytes of genre code, then its text.
            genres.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));
            var bytes = genres.SelectMany(p => p.Text).Skip(2).TakeWhile(b => b != 0).ToArray();
            genre = bytes.Length > 0 ? encoding.GetString(bytes).Trim() : null;
            if (genre?.Length == 0) genre = null;
        }

        static Dictionary<int, string> Tracks(Dictionary<int, string> all) => all.Where(p => p.Key > 0).ToDictionary();

        var info = new CdTextInfo(
            titles.GetValueOrDefault(0),
            artists.GetValueOrDefault(0),
            Tracks(titles),
            Tracks(artists),
            Tracks(Strings(Songwriter)),
            Tracks(Strings(Composer)),
            genre,
            codes.GetValueOrDefault(0) is { } upc && upc.All(char.IsAsciiDigit) && upc.Length is 12 or 13 ? upc : null,
            Tracks(codes).Where(p => p.Value.Length == 12 && p.Value.All(char.IsAsciiLetterOrDigit)).ToDictionary());
        return info.IsEmpty && info.Catalog is null && info.Isrcs.Count == 0 ? null : info;
    }

    /// <summary>Writes CD-Text packs for the album and track texts given (track 0 is the album), as a disc holds them,
    /// with the four-byte header READ TOC answers with: for the made-up disc, and the tests.</summary>
    public static byte[] Write(IReadOnlyDictionary<int, string> titles, IReadOnlyDictionary<int, string> performers, int lastTrack)
    {
        var packs = new List<byte[]>();
        var sequence = 0;
        foreach (var (type, texts) in new[] { (Title, titles), (Performer, performers) })
        {
            if (texts.Count == 0) continue;
            // Each string in turn, album first, a zero after each; a missing one is empty.
            var stream = new List<(byte Value, int Track, int Position)>();
            for (var track = 0; track <= lastTrack; track++)
            {
                var bytes = Encoding.Latin1.GetBytes(texts.GetValueOrDefault(track, ""));
                for (var i = 0; i < bytes.Length; i++) stream.Add((bytes[i], track, i));
                stream.Add((0, track, bytes.Length));
            }
            for (var at = 0; at < stream.Count; at += 12)
            {
                var pack = new byte[PackBytes];
                pack[0] = type;
                pack[1] = (byte)stream[at].Track;
                pack[2] = (byte)sequence++;
                pack[3] = (byte)Math.Min(stream[at].Position, 15);
                for (var i = 0; i < 12 && at + i < stream.Count; i++) pack[4 + i] = stream[at + i].Value;
                SetCrc(pack);
                packs.Add(pack);
            }
        }
        var size = new byte[PackBytes];
        size[0] = SizeInfo;
        size[2] = (byte)sequence;
        SetCrc(size);
        packs.Add(size);

        var answer = new byte[4 + packs.Count * PackBytes];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(answer, (ushort)(answer.Length - 2));
        for (var i = 0; i < packs.Count; i++) packs[i].CopyTo(answer, 4 + i * PackBytes);
        return answer;
    }

    /// <summary>The pack's CRC: CRC-16 (CCITT, x^16 + x^12 + x^5 + 1) of its first 16 bytes, inverted.</summary>
    private static ushort Crc(ReadOnlySpan<byte> pack)
    {
        ushort crc = 0;
        for (var i = 0; i < 16; i++)
        {
            crc ^= (ushort)(pack[i] << 8);
            for (var bit = 0; bit < 8; bit++) crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1);
        }
        return (ushort)~crc;
    }

    /// <summary>Some drives send every pack's CRC as zero rather than the disc's: those are taken as they are.</summary>
    private static bool CrcRight(ReadOnlySpan<byte> pack) => Crc(pack) == (pack[16] << 8 | pack[17]) || (pack[16] == 0 && pack[17] == 0);

    private static void SetCrc(byte[] pack)
    {
        var crc = Crc(pack);
        pack[16] = (byte)(crc >> 8);
        pack[17] = (byte)crc;
    }
}
