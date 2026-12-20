using System.Text;

namespace Strongthium.CdKeeper.Drives;

/// <summary>What one sector's Q sub-channel says: where it is (mode 1), the disc's catalog number (mode 2), or its
/// track's ISRC (mode 3).</summary>
public readonly record struct QFrame(int Mode, int Track, int Index, string? Code);

/// <summary>
/// The Q sub-channel, as a drive sends it with each sector it reads (READ CD, formatted Q: 16 bytes a sector). Most of
/// its frames say where they are; about one in a hundred carries the catalog number, or the track's ISRC, which is how
/// a disc's codes are read without asking for them track by track.
/// </summary>
public static class SubChannel
{
    public const int Bytes = 16;

    /// <summary>Reads a frame; null when it isn't one of the three modes, or its code doesn't read as one.</summary>
    public static QFrame? Read(ReadOnlySpan<byte> q)
    {
        if (q.Length < 10) return null;
        var mode = q[0] & 0x0F;
        switch (mode)
        {
            case 1:
                return Bcd(q[1]) is { } track && Bcd(q[2]) is { } index ? new QFrame(1, track, index, null) : null;
            case 2:
            {
                var digits = new StringBuilder(13);
                for (var i = 0; i < 13; i++)
                {
                    var nibble = (q[1 + i / 2] >> (i % 2 == 0 ? 4 : 0)) & 0x0F;
                    if (nibble > 9) return null;
                    digits.Append((char)('0' + nibble));
                }
                return new QFrame(2, 0, 0, digits.ToString());
            }
            case 3:
            {
                var bits = (uint)(q[1] << 24 | q[2] << 16 | q[3] << 8 | q[4]);
                var text = new StringBuilder(12);
                for (var i = 0; i < 5; i++)
                {
                    var value = (int)(bits >> (26 - 6 * i)) & 0x3F;
                    char? c = value switch
                    {
                        <= 9 => (char)('0' + value),
                        >= 0x11 and <= 0x2A => (char)('A' + value - 0x11),
                        _ => null,
                    };
                    if (c is null) return null;
                    text.Append(c.Value);
                }
                for (var i = 0; i < 7; i++)
                {
                    var nibble = (q[5 + i / 2] >> (i % 2 == 0 ? 4 : 0)) & 0x0F;
                    if (nibble > 9) return null;
                    text.Append((char)('0' + nibble));
                }
                return new QFrame(3, 0, 0, text.ToString());
            }
            default:
                return null;
        }
    }

    /// <summary>Writes a frame as a disc holds it (mode 1 at <paramref name="sector"/> in <paramref name="track"/>, or a
    /// code): for the made-up drive, and the tests.</summary>
    public static void Write(Span<byte> q, QFrame frame, int sector)
    {
        q[..Bytes].Clear();
        q[0] = (byte)frame.Mode;
        var absolute = sector + Cd.LeadIn;
        switch (frame.Mode)
        {
            case 1:
                q[1] = ToBcd(frame.Track);
                q[2] = ToBcd(frame.Index);
                q[7] = ToBcd(absolute / (60 * Cd.SectorsPerSecond));
                q[8] = ToBcd(absolute / Cd.SectorsPerSecond % 60);
                q[9] = ToBcd(absolute % Cd.SectorsPerSecond);
                break;
            case 2:
                for (var i = 0; i < 13; i++) q[1 + i / 2] |= (byte)((frame.Code![i] - '0') << (i % 2 == 0 ? 4 : 0));
                q[9] = ToBcd(absolute % Cd.SectorsPerSecond);
                break;
            case 3:
                uint bits = 0;
                for (var i = 0; i < 5; i++)
                {
                    var c = frame.Code![i];
                    var value = char.IsAsciiDigit(c) ? c - '0' : c - 'A' + 0x11;
                    bits |= (uint)value << (26 - 6 * i);
                }
                q[1] = (byte)(bits >> 24);
                q[2] = (byte)(bits >> 16);
                q[3] = (byte)(bits >> 8);
                q[4] = (byte)bits;
                for (var i = 0; i < 7; i++) q[5 + i / 2] |= (byte)((frame.Code![5 + i] - '0') << (i % 2 == 0 ? 4 : 0));
                q[9] = ToBcd(absolute % Cd.SectorsPerSecond);
                break;
        }
        var crc = Crc(q[..10]);
        q[10] = (byte)(crc >> 8);
        q[11] = (byte)crc;
    }

    /// <summary>How far a frame's place may be from the sector it came with: drives send the Q of a sector or two either
    /// side.</summary>
    public const int Drift = 10;

    /// <summary>
    /// Whether a frame is sound: its CRC (bytes 10 and 11, CRC-16 CCITT of bytes 0 to 9, inverted) right when the drive
    /// sends one, and its place where the sector is: the whole absolute time for a mode 1 frame, its frame number for
    /// the others.
    /// </summary>
    public static bool Sound(ReadOnlySpan<byte> q, int sector)
    {
        if (q.Length < 12) return false;
        if ((q[10] != 0 || q[11] != 0) && Crc(q[..10]) != (q[10] << 8 | q[11])) return false;
        var absolute = sector + Cd.LeadIn;
        if ((q[0] & 0x0F) == 1)
        {
            if (Bcd(q[7]) is not { } m || Bcd(q[8]) is not { } s || Bcd(q[9]) is not { } f) return false;
            return Math.Abs((m * 60 + s) * Cd.SectorsPerSecond + f - absolute) <= Drift;
        }
        if (Bcd(q[9]) is not { } frame || frame >= Cd.SectorsPerSecond) return false;
        var off = Math.Abs(frame - absolute % Cd.SectorsPerSecond);
        return Math.Min(off, Cd.SectorsPerSecond - off) <= Drift;
    }

    /// <summary>The Q CRC: CRC-16 (CCITT) of the frame's first ten bytes, inverted.</summary>
    public static ushort Crc(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (var b in data)
        {
            crc ^= (ushort)(b << 8);
            for (var bit = 0; bit < 8; bit++) crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1);
        }
        return (ushort)~crc;
    }

    private static int? Bcd(byte value) => (value >> 4) <= 9 && (value & 0x0F) <= 9 ? (value >> 4) * 10 + (value & 0x0F) : null;

    private static byte ToBcd(int value) => (byte)(value / 10 << 4 | value % 10);
}

/// <summary>
/// The codes and index points gathered from the Q frames of a read. A code counts once it has been read the same way
/// twice, since a frame can be read wrong, and Q frames of a scratched spot are often garbled.
/// </summary>
public sealed class SubChannelCodes
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, int> catalogs = [];
    private readonly Dictionary<(int Track, string Isrc), int> isrcs = [];
    private readonly SortedDictionary<(int Track, int Index), int> indexes = [];
    private int lastTrack;

    /// <summary>Takes the frame of <paramref name="sector"/>, if it's sound: its CRC right, when the drive sends one, and
    /// the place it says it's at no further than a few frames from the sector it came with. A scratch garbles Q frames
    /// as it does audio, and a garbled one can read as another track's.</summary>
    public void Add(ReadOnlySpan<byte> q, int sector)
    {
        if (!SubChannel.Sound(q, sector) || SubChannel.Read(q) is not { } frame) return;
        lock (gate)
        {
            switch (frame.Mode)
            {
                case 1:
                    lastTrack = frame.Track;
                    // The first sector of each index: index 0 is a track's pregap, 1 its start.
                    if (frame.Track is >= 1 and <= 99 && (!indexes.TryGetValue((frame.Track, frame.Index), out var first) || sector < first))
                        indexes[(frame.Track, frame.Index)] = sector;
                    break;
                case 2 when frame.Code!.Any(c => c != '0'):
                    catalogs[frame.Code!] = catalogs.GetValueOrDefault(frame.Code!) + 1;
                    break;
                case 3 when lastTrack > 0:
                    isrcs[(lastTrack, frame.Code!)] = isrcs.GetValueOrDefault((lastTrack, frame.Code!)) + 1;
                    break;
            }
        }
    }

    /// <summary>The catalog number read most often, if it was read at least twice.</summary>
    public string? Catalog
    {
        get
        {
            lock (gate) return catalogs.Where(p => p.Value >= 2).OrderByDescending(p => p.Value).Select(p => p.Key).FirstOrDefault();
        }
    }

    /// <summary>Each track's ISRC, the one read most often for it, if read at least twice. One given for two tracks is
    /// left out: an ISRC names one recording.</summary>
    public IReadOnlyDictionary<int, string> Isrcs
    {
        get
        {
            lock (gate)
            {
                var best = isrcs.Where(p => p.Value >= 2).GroupBy(p => p.Key.Track)
                    .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.Value).First().Key.Isrc);
                var repeated = best.GroupBy(p => p.Value).Where(g => g.Count() > 1).SelectMany(g => g.Select(p => p.Key)).ToList();
                foreach (var track in repeated) best.Remove(track);
                return best;
            }
        }
    }

    /// <summary>Where each track's indexes start, as read: index 0 (its pregap), 1 (the track itself), and any others.</summary>
    public IReadOnlyDictionary<(int Track, int Index), int> Indexes
    {
        get
        {
            lock (gate) return new Dictionary<(int, int), int>(indexes);
        }
    }
}
