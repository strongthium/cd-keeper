using System.Buffers.Binary;

namespace Strongthium.CdKeeper.Drives;

/// <summary>
/// A made-up audio CD: a table of contents, and audio worked out from each sample's place, so any part of it can be
/// read again and compared without being stored. Nothing on it comes from a real disc.
/// </summary>
public sealed class FakeDisc(DiscLayout layout, uint seed = 1)
{
    public DiscLayout Layout { get; } = layout;

    public uint Seed { get; } = seed;

    /// <summary>Its CD-Text as a drive sends it (<see cref="CdText.Write"/>), its catalog number and its tracks' ISRCs:
    /// none unless given.</summary>
    public byte[]? CdTextPacks { get; init; }
    public string? Catalog { get; init; }
    public IReadOnlyDictionary<int, string> Isrcs { get; init; } = new Dictionary<int, string>();

    /// <summary>A stereo sample, left and right, at <paramref name="index"/> samples from the first track's start:
    /// two notes and a little noise, quiet in the first and last second of each track, as songs are.</summary>
    public (short Left, short Right) Sample(long index)
    {
        if (index < 0) return (0, 0);
        var sector = (int)(index / Cd.SamplesPerSector);
        if (sector >= Layout.LeadOut) return (0, 0);
        var track = TrackAt(sector);
        if (track is null || track.Data) return (0, 0);
        var noise = Mix((ulong)index * 0x9E3779B97F4A7C15UL ^ Seed);
        var t = index / 44100.0;
        var tone = 0.45 * Math.Sin(2 * Math.PI * (220 + 20 * track.Number) * t) + 0.2 * Math.Sin(2 * Math.PI * (330 + 15 * track.Number) * t);
        var fromStart = sector - track.Start;
        var toEnd = Layout.End(IndexOf(track)) - sector;
        var fade = Math.Clamp(Math.Min(fromStart, toEnd) / (double)Cd.SectorsPerSecond, 0.05, 1);
        var left = fade * (tone + ((int)(noise & 0xFFFF) - 32768) / 32768.0 * 0.05);
        var right = fade * (0.8 * tone + ((int)(noise >> 16 & 0xFFFF) - 32768) / 32768.0 * 0.05);
        return ((short)Math.Round(left * 30000), (short)Math.Round(right * 30000));
    }

    /// <summary>A sector's audio, 2,352 bytes, starting <paramref name="offset"/> samples later than it should, as a
    /// drive with that read offset sends it.</summary>
    public void Sector(int sector, int offset, Span<byte> audio)
    {
        var track = TrackAt(sector);
        if (track is { Data: true })
        {
            // A data sector isn't audio: its bytes, as a drive reading it as audio would give them.
            for (var i = 0; i < Cd.SectorBytes; i++) audio[i] = (byte)Mix((ulong)sector * 4099 + (ulong)i ^ Seed);
            return;
        }
        var first = (long)sector * Cd.SamplesPerSector + offset;
        for (var i = 0; i < Cd.SamplesPerSector; i++)
        {
            var (left, right) = Sample(first + i);
            BinaryPrimitives.WriteInt16LittleEndian(audio[(i * 4)..], left);
            BinaryPrimitives.WriteInt16LittleEndian(audio[(i * 4 + 2)..], right);
        }
    }

    /// <summary>A sector's Q frame: where it is, but for one in a hundred, which carries the catalog number, and another,
    /// the track's ISRC, when the disc has them.</summary>
    public void Q(int sector, Span<byte> q)
    {
        var track = TrackAt(sector);
        var number = track?.Number ?? 1;
        if (sector % 100 == 1 && Catalog is { } catalog) SubChannel.Write(q, new QFrame(2, 0, 0, catalog), sector);
        else if (sector % 100 == 2 && Isrcs.TryGetValue(number, out var isrc)) SubChannel.Write(q, new QFrame(3, 0, 0, isrc), sector);
        else SubChannel.Write(q, new QFrame(1, number, 1, null), sector);
    }

    public TrackEntry? TrackAt(int sector)
    {
        TrackEntry? found = null;
        foreach (var track in Layout.Tracks)
            if (track.Start <= sector) found = track;
        return found;
    }

    private int IndexOf(TrackEntry track)
    {
        for (var i = 0; i < Layout.Tracks.Count; i++)
            if (ReferenceEquals(Layout.Tracks[i], track)) return i;
        return -1;
    }

    private static ulong Mix(ulong x)
    {
        x ^= x >> 33;
        x *= 0xFF51AFD7ED558CCDUL;
        x ^= x >> 33;
        x *= 0xC4CEB9FE1A85EC53UL;
        return x ^ (x >> 33);
    }

    /// <summary>A disc of <paramref name="lengths"/> (seconds), one track each, starting at sector 0.</summary>
    public static FakeDisc OfLengths(params double[] lengths) => Seeded(1, lengths);

    /// <summary>The same, with audio of its own: discs of other seeds sound different.</summary>
    public static FakeDisc Seeded(uint seed, params double[] lengths)
    {
        var tracks = new List<TrackEntry>();
        var at = 0;
        for (var i = 0; i < lengths.Length; i++)
        {
            tracks.Add(new TrackEntry(i + 1, at));
            at += (int)Math.Round(lengths[i] * Cd.SectorsPerSecond);
        }
        return new FakeDisc(new DiscLayout(tracks, at), seed);
    }
}

/// <summary>
/// A drive that reads a <see cref="FakeDisc"/>, for the tests and the sample: as fast or as slow as asked, with the read
/// offset, the bad sectors and the C2 errors it's given. It counts what it's asked, so tests can say how often a sector
/// was read.
/// </summary>
public sealed class FakeDrive(string letter, string name = "Strongthium Test Drive", string? serial = null) : ICdDrive
{
    private readonly Lock gate = new();
    private readonly Dictionary<int, int> reads = [];
    private FakeDisc? disc;

    public string Path => @"fake:\" + Letter;
    public string Letter { get; } = letter;
    public string Name { get; } = name;
    public string? Serial { get; } = serial;
    public bool IsVirtual { get; init; }
    public bool SupportsC2 { get; init; } = true;
    public int MaxSectorsPerRead { get; init; } = 26;

    /// <summary>Its read offset correction, as AccurateRip lists drives': a drive of +6 reads 6 samples early, so what it
    /// sends at sample n is the disc's sample n - 6, and reading takes the disc's sample n from the drive's n + 6.</summary>
    public int ReadOffset { get; init; }

    public bool SupportsQ { get; init; } = true;

    /// <summary>How many sectors have been read with their Q sub-channel asked for.</summary>
    public int SectorsWithQ { get; private set; }

    /// <summary>How long a sector takes: none by default. 1x is 1/75 of a second.</summary>
    public TimeSpan SectorTime { get; set; }

    /// <summary>Sectors it never reads: each read of one throws.</summary>
    public HashSet<int> Unreadable { get; } = [];

    /// <summary>Sectors it fails to read this many times before reading them right.</summary>
    public Dictionary<int, int> FailsFirst { get; } = [];

    /// <summary>Sectors it reads wrong, with C2 errors where they're wrong, this many times before reading them right
    /// (with <c>int.MaxValue</c>, always).</summary>
    public Dictionary<int, int> WrongFirst { get; } = [];

    /// <summary>Sectors it reads wrong the same way every time, with no C2 error: what only a checksum finds.</summary>
    public HashSet<int> AlwaysWrong { get; } = [];

    /// <summary>Sectors it always gives the same, and always with C2 errors: a deep scratch, or a disc made with errors on
    /// purpose.</summary>
    public HashSet<int> AlwaysWithErrors { get; } = [];

    /// <summary>Whether a read of more than one sector that runs up to the disc's last sector comes back wrong, every sector
    /// of it, with no C2 error, as an ASUS SBW-06D2X-U's does.</summary>
    public bool WrongToTheEnd { get; init; }

    public bool Ejected { get; private set; }

    /// <summary>Every sector read since the drive was made, whatever discs were in it.</summary>
    public long SectorsRead => Interlocked.Read(ref sectorsRead);

    private long sectorsRead;

    public int SpeedAsked { get; private set; }

    public event EventHandler? MediaChanged;

    /// <summary>Puts a disc in (or takes it out, with null), as a person closing the tray would.</summary>
    public void Insert(FakeDisc? inserted)
    {
        lock (gate)
        {
            disc = inserted;
            Ejected = inserted is null;
            reads.Clear();
        }
        MediaChanged?.Invoke(this, EventArgs.Empty);
    }

    public FakeDisc? Disc
    {
        get { lock (gate) return disc; }
    }

    /// <summary>How many times a sector has been read since the disc went in.</summary>
    public int ReadsOf(int sector)
    {
        lock (gate) return reads.GetValueOrDefault(sector);
    }

    /// <summary>Called at each look at the disc's table of contents, once the answer is settled and before it's given: for
    /// putting a disc in at just that moment.</summary>
    public Action? Looked { get; set; }

    public DiscLayout? ReadLayout()
    {
        DiscLayout? layout;
        lock (gate) layout = disc?.Layout;
        Looked?.Invoke();
        return layout;
    }

    public byte[]? ReadCdText() => Disc?.CdTextPacks;

    public string? ReadCatalog() => Disc?.Catalog;

    public string? ReadIsrc(int track) => Disc?.Isrcs.GetValueOrDefault(track);

    public void Read(int sector, int count, Span<byte> audio, Span<byte> c2, Span<byte> q = default, bool fresh = false)
    {
        if (count < 1 || count > MaxSectorsPerRead) throw new ArgumentOutOfRangeException(nameof(count), $"{count} sectors, and it reads 1 to {MaxSectorsPerRead} at once.");
        if (audio.Length < count * Cd.SectorBytes || (!c2.IsEmpty && c2.Length < count * Cd.C2Bytes) || (!q.IsEmpty && q.Length < count * SubChannel.Bytes))
            throw new ArgumentException("The buffers are too small.");
        if (!q.IsEmpty)
        {
            q[..(count * SubChannel.Bytes)].Clear();
            SectorsWithQ += count;
        }
        FakeDisc current;
        lock (gate)
            current = disc ?? throw new DriveReadException(sector, "There's no disc in the drive.");
        if (sector < 0 || sector + count > current.Layout.LeadOut) throw new DriveReadException(sector, $"Sectors {sector} to {sector + count - 1} aren't on the disc.");
        if (SectorTime > TimeSpan.Zero) Thread.Sleep(SectorTime * count);
        if (!c2.IsEmpty) c2[..(count * Cd.C2Bytes)].Clear();
        for (var i = 0; i < count; i++)
        {
            var at = sector + i;
            Interlocked.Increment(ref sectorsRead);
            int times;
            lock (gate)
            {
                times = reads.GetValueOrDefault(at);
                reads[at] = times + 1;
            }
            if (Unreadable.Contains(at) || FailsFirst.GetValueOrDefault(at) > times)
                throw new DriveReadException(at, $"Sector {at} can't be read.");
            var target = audio.Slice(i * Cd.SectorBytes, Cd.SectorBytes);
            current.Sector(at, -ReadOffset, target);
            if (!q.IsEmpty && SupportsQ) current.Q(at, q.Slice(i * SubChannel.Bytes, SubChannel.Bytes));
            if (WrongToTheEnd && count > 1 && sector + count == current.Layout.LeadOut)
                for (var b = 0; b < Cd.SectorBytes; b += 97) target[b] ^= 0x33;
            if (AlwaysWithErrors.Contains(at) && SupportsC2 && !c2.IsEmpty) c2[i * Cd.C2Bytes + 7] = 0xFF;
            var wrong = WrongFirst.GetValueOrDefault(at) > times;
            if (wrong || AlwaysWrong.Contains(at))
            {
                // A scratch: some bytes in the middle of the sector come back changed, differently each read unless it's
                // always the same.
                var salt = AlwaysWrong.Contains(at) ? 0 : times + 1;
                for (var b = 1000; b < 1040; b++) target[b] ^= (byte)(0x5A + salt);
                if (wrong && SupportsC2 && !c2.IsEmpty)
                    for (var b = 1000; b < 1040; b++) c2[i * Cd.C2Bytes + b / 8] |= (byte)(0x80 >> (b % 8));
            }
        }
    }

    public void SetSpeed(int? kilobytesPerSecond) => SpeedAsked = kilobytesPerSecond ?? 0;

    public void Eject() => Insert(null);

    public void Dispose()
    {
    }
}
