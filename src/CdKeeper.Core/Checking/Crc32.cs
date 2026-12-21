namespace Strongthium.CdKeeper.Checking;

/// <summary>
/// CRC-32 as zip and PNG compute it (IEEE 802.3, reflected, polynomial EDB88320h, starting from all ones and inverted at
/// the end). <see cref="Sliding"/> keeps the CRC of a window of fixed length as it moves along, without reading the
/// window again: what finding a read offset needs, trying thousands of places.
/// </summary>
public static class Crc32
{
    private const uint Polynomial = 0xEDB88320;
    private static readonly uint[][] Tables = MakeTables();

    private static uint[][] MakeTables()
    {
        var tables = new uint[8][];
        for (var t = 0; t < 8; t++) tables[t] = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var bit = 0; bit < 8; bit++) c = (c & 1) != 0 ? Polynomial ^ (c >> 1) : c >> 1;
            tables[0][i] = c;
        }
        for (var i = 0; i < 256; i++)
            for (var t = 1; t < 8; t++) tables[t][i] = (tables[t - 1][i] >> 8) ^ tables[0][tables[t - 1][i] & 0xFF];
        return tables;
    }

    public const uint Start = 0xFFFFFFFF;

    /// <summary>The CRC of <paramref name="data"/>.</summary>
    public static uint Of(ReadOnlySpan<byte> data) => Finish(Update(Start, data));

    public static uint Finish(uint register) => ~register;

    /// <summary>Carries a CRC's register on over more data, eight bytes a step: start from <see cref="Start"/>, and
    /// <see cref="Finish"/> at the end.</summary>
    public static uint Update(uint register, ReadOnlySpan<byte> data)
    {
        var t = Tables;
        var i = 0;
        for (; i + 8 <= data.Length; i += 8)
        {
            var low = register ^ (uint)(data[i] | data[i + 1] << 8 | data[i + 2] << 16 | data[i + 3] << 24);
            register = t[7][low & 0xFF] ^ t[6][(low >> 8) & 0xFF] ^ t[5][(low >> 16) & 0xFF] ^ t[4][low >> 24]
                ^ t[3][data[i + 4]] ^ t[2][data[i + 5]] ^ t[1][data[i + 6]] ^ t[0][data[i + 7]];
        }
        for (; i < data.Length; i++) register = (register >> 8) ^ t[0][(register ^ data[i]) & 0xFF];
        return register;
    }

    /// <summary>
    /// The CRC of a window of fixed length as it slides along. The register a CRC ends with is linear in the data, so
    /// a byte taken off the window's front takes away what it alone gave, which is that byte's register carried over
    /// the bytes after it (looked up, once per place in a step); one added at the end is the usual step. The CRC is that
    /// register with what the starting all-ones, carried over the window's length, gives.
    /// </summary>
    public sealed class Sliding
    {
        private readonly uint[][] leaving;
        private readonly uint fromStart;
        private uint linear;

        /// <summary>A window holding <paramref name="window"/> as it starts, sliding <paramref name="step"/> bytes at a time.</summary>
        public Sliding(ReadOnlySpan<byte> window, int step) : this(window.Length, Update(0, window), step)
        {
        }

        /// <summary>A window of <paramref name="length"/> bytes whose register, from zero rather than the usual start, is
        /// <paramref name="linear"/> (<c>Update(0, window)</c>, worked out as the window streams past).</summary>
        public Sliding(long length, uint linear, int step)
        {
            if (step < 1 || step > length) throw new ArgumentOutOfRangeException(nameof(step));
            Step = step;

            leaving = new uint[step][];
            for (var k = 0; k < step; k++)
            {
                // The k-th byte taken off in a step is at the front with length - 1 - k bytes after it.
                var after = PowerOfX(8L * (length - 1 - k));
                leaving[k] = new uint[256];
                for (var b = 0; b < 256; b++) leaving[k][b] = Multiply(Update(0, [(byte)b]), after);
            }
            fromStart = Multiply(Start, PowerOfX(8L * length));
            this.linear = linear;
        }

        public int Step { get; }

        /// <summary>The CRC of the window as it is.</summary>
        public uint Value => Finish(linear ^ fromStart);

        /// <summary>Slides the window on by <see cref="Step"/> bytes: <paramref name="off"/> are the bytes leaving its front,
        /// <paramref name="on"/> those joining its end.</summary>
        public void Slide(ReadOnlySpan<byte> off, ReadOnlySpan<byte> on)
        {
            for (var k = 0; k < Step; k++) linear ^= leaving[k][off[k]];
            linear = Update(linear, on[..Step]);
        }
    }

    /// <summary>The CRC of two pieces of data one after the other, from their CRCs and the second's length in bytes.</summary>
    public static uint Combine(uint first, uint second, long secondLength) => Multiply(first, PowerOfX(8 * secondLength)) ^ second;

    // ---- Arithmetic on registers as polynomials modulo the CRC's, in its reflected order (bit 31 is x^0) ----

    private const uint One = 0x80000000;

    private static uint Multiply(uint a, uint b)
    {
        uint product = 0;
        for (var m = One; m != 0; m >>= 1)
        {
            if ((a & m) != 0) product ^= b;
            b = (b & 1) != 0 ? (b >> 1) ^ Polynomial : b >> 1;
        }
        return product;
    }

    /// <summary>x to the power <paramref name="n"/>, by squaring.</summary>
    private static uint PowerOfX(long n)
    {
        var result = One;
        var power = One >> 1;   // x
        for (; n > 0; n >>= 1)
        {
            if ((n & 1) != 0) result = Multiply(result, power);
            power = Multiply(power, power);
        }
        return result;
    }
}
