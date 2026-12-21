namespace Strongthium.CdKeeper.Flac;

/// <summary>Writes bits most significant first, as FLAC lays them out, into a growing buffer.</summary>
internal sealed class BitWriter
{
    private byte[] buffer;
    private int length;          // whole bytes written
    private ulong pending;       // bits not yet written out, at the low end
    private int pendingBits;

    public BitWriter(int capacity = 1 << 16) => buffer = new byte[capacity];

    /// <summary>The bits written so far, counting those not yet a whole byte.</summary>
    public long BitCount => (long)length * 8 + pendingBits;

    public void Reset()
    {
        length = 0;
        pending = 0;
        pendingBits = 0;
    }

    public void Write(uint value, int bits)
    {
        if (bits == 0) return;
        if (bits > 32) throw new ArgumentOutOfRangeException(nameof(bits));
        pending = (pending << bits) | (value & (bits == 32 ? 0xFFFFFFFF : (1u << bits) - 1));
        pendingBits += bits;
        while (pendingBits >= 8)
        {
            pendingBits -= 8;
            Put((byte)(pending >> pendingBits));
        }
    }

    public void WriteSigned(int value, int bits) => Write((uint)value, bits);

    /// <summary>A number in unary: that many zeros, then a one.</summary>
    public void WriteUnary(uint zeros)
    {
        while (zeros >= 32)
        {
            Write(0, 32);
            zeros -= 32;
        }
        Write(1, (int)zeros + 1);
    }

    /// <summary>A residual in Rice code with parameter k: folded to unsigned (0, -1, 1, -2, ...), its high part in unary,
    /// its low k bits as they are.</summary>
    public void WriteRice(int value, int k)
    {
        var folded = (uint)((value << 1) ^ (value >> 31));
        WriteUnary(folded >> k);
        if (k > 0) Write(folded, k);
    }

    /// <summary>FLAC's UTF-8-like coding of a frame number.</summary>
    public void WriteUtf8(ulong value)
    {
        if (value < 0x80)
        {
            Write((uint)value, 8);
            return;
        }
        var extra = value < 0x800 ? 1 : value < 0x10000 ? 2 : value < 0x200000 ? 3 : value < 0x4000000 ? 4 : 5;
        var lead = (uint)((0xFF00 >> (extra + 1)) & 0xFF) | (uint)(value >> (6 * extra));
        Write(lead, 8);
        for (var i = extra - 1; i >= 0; i--) Write(0x80u | (uint)((value >> (6 * i)) & 0x3F), 8);
    }

    /// <summary>Fills up the last byte with zeros.</summary>
    public void AlignToByte()
    {
        if (pendingBits > 0) Write(0, 8 - pendingBits);
    }

    /// <summary>The whole bytes written (after <see cref="AlignToByte"/>).</summary>
    public ReadOnlySpan<byte> Bytes => buffer.AsSpan(0, length);

    private void Put(byte value)
    {
        if (length == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
        buffer[length++] = value;
    }
}

/// <summary>Reads bits most significant first.</summary>
internal sealed class BitReader(byte[] data, int start, int end)
{
    private int at = start;      // next byte
    private ulong cache;
    private int cached;

    public int BytePosition => at - cached / 8;

    public bool AtEnd => at >= end && cached == 0;

    private void Fill()
    {
        while (cached <= 56 && at < end)
        {
            cache |= (ulong)data[at++] << (56 - cached);
            cached += 8;
        }
    }

    public uint Read(int bits)
    {
        if (bits == 0) return 0;
        if (cached < bits) Fill();
        if (cached < bits) throw new InvalidDataException("The FLAC data ends early.");
        var value = (uint)(cache >> (64 - bits));
        cache <<= bits;
        cached -= bits;
        return value;
    }

    public int ReadSigned(int bits)
    {
        var value = Read(bits);
        return bits == 0 ? 0 : (int)(value << (32 - bits)) >> (32 - bits);
    }

    public uint ReadUnary()
    {
        uint zeros = 0;
        while (true)
        {
            if (cached == 0) Fill();
            if (cached == 0) throw new InvalidDataException("The FLAC data ends early.");
            if (cache == 0)
            {
                zeros += (uint)cached;
                cached = 0;
                continue;
            }
            var leading = System.Numerics.BitOperations.LeadingZeroCount(cache);
            if (leading >= cached)
            {
                zeros += (uint)cached;
                cache = 0;
                cached = 0;
                continue;
            }
            zeros += (uint)leading;
            cache <<= leading + 1;
            cached -= leading + 1;
            return zeros;
        }
    }

    public int ReadRice(int k)
    {
        var folded = (ReadUnary() << k) | Read(k);
        return (int)(folded >> 1) ^ -(int)(folded & 1);
    }

    public ulong ReadUtf8()
    {
        var lead = Read(8);
        if (lead < 0x80) return lead;
        var extra = System.Numerics.BitOperations.LeadingZeroCount(~(lead << 24)) - 1;
        if (extra is < 1 or > 6) throw new InvalidDataException("A FLAC frame number is malformed.");
        ulong value = lead & (0x3Fu >> extra);
        for (var i = 0; i < extra; i++)
        {
            var next = Read(8);
            if ((next & 0xC0) != 0x80) throw new InvalidDataException("A FLAC frame number is malformed.");
            value = (value << 6) | (next & 0x3F);
        }
        return value;
    }

    public void AlignToByte() => Read(cached % 8);
}

/// <summary>FLAC's two checksums: CRC-8 (polynomial 07h) of a frame's header, and CRC-16 (8005h) of the whole frame.</summary>
internal static class FlacCrc
{
    private static readonly byte[] Crc8Table = Make8();
    private static readonly ushort[] Crc16Table = Make16();

    private static byte[] Make8()
    {
        var table = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var c = (byte)i;
            for (var b = 0; b < 8; b++) c = (byte)((c & 0x80) != 0 ? (c << 1) ^ 0x07 : c << 1);
            table[i] = c;
        }
        return table;
    }

    private static ushort[] Make16()
    {
        var table = new ushort[256];
        for (var i = 0; i < 256; i++)
        {
            var c = (ushort)(i << 8);
            for (var b = 0; b < 8; b++) c = (ushort)((c & 0x8000) != 0 ? (c << 1) ^ 0x8005 : c << 1);
            table[i] = c;
        }
        return table;
    }

    public static byte Crc8(ReadOnlySpan<byte> data)
    {
        byte crc = 0;
        foreach (var b in data) crc = Crc8Table[crc ^ b];
        return crc;
    }

    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (var b in data) crc = (ushort)((crc << 8) ^ Crc16Table[(crc >> 8) ^ b]);
        return crc;
    }
}
