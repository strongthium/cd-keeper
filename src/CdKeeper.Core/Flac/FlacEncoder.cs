using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Strongthium.CdKeeper.Flac;

/// <summary>
/// Encodes CD audio (44.1 kHz, 16-bit stereo) to FLAC, written here from FLAC's published format. Each block of 4,096
/// samples is tried four ways (left and right, left and side, side and right, mid and side) and kept the smallest way;
/// each channel is tried with FLAC's fixed predictors and with linear prediction up to order 12, and its residual is
/// Rice coded in up to 64 partitions, each with its own parameter. That is about what <c>flac -8</c> does.
/// </summary>
public sealed class FlacEncoder : IDisposable
{
    public const int BlockSize = 4096;
    public const int SampleRate = 44100;
    private const int MaxLpcOrder = 12;
    private const int MaxPartitionOrder = 6;
    private const int Precision = 12;

    private readonly Stream output;
    private readonly long streamInfoAt;
    private readonly IncrementalHash md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
    private readonly BitWriter frame = new(1 << 15);
    private readonly int[][] channels = [new int[BlockSize], new int[BlockSize], new int[BlockSize], new int[BlockSize]];
    private readonly short[] pending = new short[BlockSize * 2];
    private int pendingSamples;
    private long frames, samples;
    private int minFrame = int.MaxValue, maxFrame;
    private bool finished;

    /// <summary>Starts a FLAC stream in <paramref name="output"/> (which has to be seekable, so STREAMINFO can be filled in
    /// at the end), with these metadata blocks after STREAMINFO.</summary>
    public FlacEncoder(Stream output, IReadOnlyList<MetadataBlock> metadata)
    {
        if (!output.CanSeek) throw new ArgumentException("The output has to be seekable.", nameof(output));
        this.output = output;
        output.Write("fLaC"u8);
        streamInfoAt = output.Position;
        MetadataBlock.StreamInfo(new byte[34]).Write(output, last: metadata.Count == 0);
        for (var i = 0; i < metadata.Count; i++) metadata[i].Write(output, last: i == metadata.Count - 1);
    }

    /// <summary>Adds samples: interleaved left and right, 16-bit little-endian, 4 bytes a sample.</summary>
    public void Write(ReadOnlySpan<byte> audio)
    {
        if (finished) throw new InvalidOperationException("The stream is finished.");
        md5.AppendData(audio);
        var count = audio.Length / 4;
        for (var i = 0; i < count; i++)
        {
            pending[pendingSamples * 2] = BinaryPrimitives.ReadInt16LittleEndian(audio[(i * 4)..]);
            pending[pendingSamples * 2 + 1] = BinaryPrimitives.ReadInt16LittleEndian(audio[(i * 4 + 2)..]);
            if (++pendingSamples == BlockSize)
            {
                EncodeBlock(BlockSize);
                pendingSamples = 0;
            }
        }
    }

    /// <summary>Encodes what's left and fills in STREAMINFO: the frame sizes, the sample count and the MD5 of the audio.</summary>
    public void Finish()
    {
        if (finished) return;
        if (pendingSamples > 0) EncodeBlock(pendingSamples);
        finished = true;
        var info = new byte[34];
        BinaryPrimitives.WriteUInt16BigEndian(info, BlockSize);
        BinaryPrimitives.WriteUInt16BigEndian(info.AsSpan(2), BlockSize);
        if (frames == 0) minFrame = maxFrame = 0;
        Write24(info.AsSpan(4), minFrame);
        Write24(info.AsSpan(7), maxFrame);
        // 20 bits of sample rate, 3 of channels less one, 5 of bits a sample less one, 36 of the sample count.
        var packed = (ulong)SampleRate << 44 | 1UL << 41 | 15UL << 36 | (ulong)samples;
        BinaryPrimitives.WriteUInt64BigEndian(info.AsSpan(10), packed);
        md5.GetHashAndReset().CopyTo(info, 18);
        var end = output.Position;
        output.Position = streamInfoAt + 4;
        output.Write(info);
        output.Position = end;
        output.Flush();
    }

    public long Samples => samples + pendingSamples;

    public void Dispose()
    {
        Finish();
        md5.Dispose();
    }

    private static void Write24(Span<byte> into, int value)
    {
        into[0] = (byte)(value >> 16);
        into[1] = (byte)(value >> 8);
        into[2] = (byte)value;
    }

    // ---- A frame ----

    private void EncodeBlock(int count)
    {
        var left = channels[0];
        var right = channels[1];
        var mid = channels[2];
        var side = channels[3];
        for (var i = 0; i < count; i++)
        {
            int l = pending[i * 2], r = pending[i * 2 + 1];
            left[i] = l;
            right[i] = r;
            mid[i] = (l + r) >> 1;
            side[i] = l - r;
        }

        // Each channel's best subframe, and the way of pairing them that's smallest.
        var plans = new Subframe[4];
        for (var c = 0; c < 4; c++) plans[c] = Plan(channels[c].AsSpan(0, count), c == 3 ? 17 : 16);
        var ways = new (int Assignment, int A, int B)[] { (0b0001, 0, 1), (0b1000, 0, 3), (0b1001, 3, 1), (0b1010, 2, 3) };
        var best = ways.MinBy(w => plans[w.A].Bits + plans[w.B].Bits);

        frame.Reset();
        // The header: sync, fixed block size, the size (4,096, or "16 bits at the end"), 44.1 kHz, the channels, 16 bits.
        frame.Write(0b11111111111110, 14);
        frame.Write(0, 1);
        frame.Write(0, 1);
        frame.Write(count == BlockSize ? 0b1100u : 0b0111u, 4);
        frame.Write(0b1001, 4);
        frame.Write((uint)best.Assignment, 4);
        frame.Write(0b100, 3);
        frame.Write(0, 1);
        frame.WriteUtf8((ulong)frames);
        if (count != BlockSize) frame.Write((uint)(count - 1), 16);
        frame.Write(FlacCrc.Crc8(frame.Bytes), 8);

        Emit(plans[best.A], channels[best.A].AsSpan(0, count), best.A == 3 ? 17 : 16);
        Emit(plans[best.B], channels[best.B].AsSpan(0, count), best.B == 3 ? 17 : 16);

        frame.AlignToByte();
        frame.Write(FlacCrc.Crc16(frame.Bytes), 16);
        var bytes = frame.Bytes;
        output.Write(bytes);
        minFrame = Math.Min(minFrame, bytes.Length);
        maxFrame = Math.Max(maxFrame, bytes.Length);
        frames++;
        samples += count;
    }

    // ---- Choosing a subframe ----

    private enum Kind { Constant, Verbatim, Fixed, Lpc }

    private sealed class Subframe
    {
        public Kind Kind;
        public int Order;
        public int[] Coefficients = [];
        public int Shift;
        public int[] Residual = [];
        public int PartitionOrder;
        public int[] Parameters = [];
        public long Bits;
    }

    private static Subframe Plan(ReadOnlySpan<int> x, int bps)
    {
        var n = x.Length;
        var constant = true;
        for (var i = 1; i < n && constant; i++) constant = x[i] == x[0];
        if (constant) return new Subframe { Kind = Kind.Constant, Bits = 8 + bps };

        var verbatim = new Subframe { Kind = Kind.Verbatim, Bits = 8 + (long)bps * n };
        var best = verbatim;

        // FLAC's fixed predictors, orders 0 to 4: the one whose residual is smallest in all, from one pass of sums, is
        // the one coded.
        if (n > 4)
        {
            var sums = new long[5];
            for (var i = 4; i < n; i++)
            {
                long e0 = x[i], e1 = e0 - x[i - 1], e2 = e1 - (x[i - 1] - x[i - 2]);
                var e3 = e2 - (x[i - 1] - 2L * x[i - 2] + x[i - 3]);
                var e4 = e3 - (x[i - 1] - 3L * x[i - 2] + 3L * x[i - 3] - x[i - 4]);
                sums[0] += Math.Abs(e0);
                sums[1] += Math.Abs(e1);
                sums[2] += Math.Abs(e2);
                sums[3] += Math.Abs(e3);
                sums[4] += Math.Abs(e4);
            }
            var order = Array.IndexOf(sums, sums.Min());
            var residual = new int[n - order];
            for (var i = order; i < n; i++)
            {
                residual[i - order] = order switch
                {
                    0 => x[i],
                    1 => x[i] - x[i - 1],
                    2 => x[i] - 2 * x[i - 1] + x[i - 2],
                    3 => x[i] - 3 * x[i - 1] + 3 * x[i - 2] - x[i - 3],
                    _ => x[i] - 4 * x[i - 1] + 6 * x[i - 2] - 4 * x[i - 3] + x[i - 4],
                };
            }
            var candidate = new Subframe { Kind = Kind.Fixed, Order = order, Residual = residual };
            candidate.Bits = 8 + (long)order * bps + Rice(candidate, n, order);
            if (candidate.Bits < best.Bits) best = candidate;
        }

        // Linear prediction: the autocorrelation of the windowed block, Levinson-Durbin, then the best orders tried.
        if (n > MaxLpcOrder * 2)
        {
            var orders = Math.Min(MaxLpcOrder, n - 1);
            var lpc = LpcCoefficients(x, orders, out var errors);
            // The orders the prediction error says are best, and a few beside them.
            var tried = Enumerable.Range(1, orders).OrderBy(o => EstimatedBits(errors[o], n, o)).Take(2);
            foreach (var order in tried)
            {
                if (Quantize(lpc[order], out var q, out var shift) is false) continue;
                var residual = new int[n - order];
                var overflow = false;
                for (var i = order; i < n; i++)
                {
                    long sum = 0;
                    for (var j = 0; j < order; j++) sum += (long)q[j] * x[i - 1 - j];
                    var r = x[i] - (sum >> shift);
                    if (r is > int.MaxValue / 2 or < int.MinValue / 2) overflow = true;
                    residual[i - order] = (int)r;
                }
                if (overflow) continue;
                var candidate = new Subframe { Kind = Kind.Lpc, Order = order, Coefficients = q, Shift = shift, Residual = residual };
                candidate.Bits = 8 + (long)order * bps + 4 + 5 + (long)order * Precision + Rice(candidate, n, order);
                if (candidate.Bits < best.Bits) best = candidate;
            }
        }
        return best;
    }

    private static double EstimatedBits(double error, int n, int order) =>
        error <= 0 ? 0 : 0.5 * Math.Log2(Math.Max(error, 1e-9)) * (n - order) + order * (16 + Precision);

    /// <summary>The predictor coefficients for every order to <paramref name="orders"/>, and each order's error.</summary>
    private static double[][] LpcCoefficients(ReadOnlySpan<int> x, int orders, out double[] errors)
    {
        var n = x.Length;
        // A Tukey window (a cosine taper over its first and last quarter), which keeps the block's edges from
        // spoiling the prediction.
        var w = new double[n];
        var taper = n / 4;
        for (var i = 0; i < n; i++)
        {
            var weight = 1.0;
            if (i < taper) weight = 0.5 * (1 - Math.Cos(Math.PI * i / taper));
            else if (i >= n - taper) weight = 0.5 * (1 - Math.Cos(Math.PI * (n - 1 - i) / taper));
            w[i] = x[i] * weight;
        }
        var r = new double[orders + 1];
        for (var lag = 0; lag <= orders; lag++)
        {
            double sum = 0;
            for (var i = lag; i < n; i++) sum += w[i] * w[i - lag];
            r[lag] = sum;
        }
        var result = new double[orders + 1][];
        errors = new double[orders + 1];
        var a = new double[orders + 1];
        var error = r[0];
        errors[0] = error / n;
        for (var i = 1; i <= orders; i++)
        {
            if (error <= 0)
            {
                result[i] = (double[])(result[i - 1] ?? new double[0]).Clone();
                Array.Resize(ref result[i], i);
                errors[i] = errors[i - 1];
                continue;
            }
            var k = r[i];
            for (var j = 1; j < i; j++) k -= a[j] * r[i - j];
            k /= error;
            var next = (double[])a.Clone();
            next[i] = k;
            for (var j = 1; j < i; j++) next[j] = a[j] - k * a[i - j];
            a = next;
            error *= 1 - k * k;
            errors[i] = error / n;
            result[i] = a[1..(i + 1)];
        }
        return result;
    }

    /// <summary>Coefficients to <see cref="Precision"/>-bit integers and a shift, carrying each one's rounding to the next.</summary>
    private static bool Quantize(double[] coefficients, out int[] q, out int shift)
    {
        q = new int[coefficients.Length];
        shift = 0;
        var largest = coefficients.Max(Math.Abs);
        if (largest <= 0 || double.IsNaN(largest)) return false;
        var magnitude = (int)Math.Floor(Math.Log2(largest)) + 1;
        shift = Math.Clamp(Precision - 1 - magnitude, 0, 15);
        var most = (1 << (Precision - 1)) - 1;
        var least = -(1 << (Precision - 1));
        double carry = 0;
        for (var i = 0; i < coefficients.Length; i++)
        {
            var scaled = coefficients[i] * (1 << shift) + carry;
            var rounded = (int)Math.Round(scaled);
            q[i] = Math.Clamp(rounded, least, most);
            carry = scaled - q[i];
        }
        return true;
    }

    // ---- Rice coding ----

    /// <summary>
    /// The fewest bits the residual takes in Rice code, as estimated: the partition order and each partition's parameter
    /// are chosen and kept in the subframe. The sums are made once, for the finest partitions, and added up for the
    /// coarser ones; a partition of n values summing to S takes about n(k + 1) + S / 2^k bits with parameter k.
    /// </summary>
    private static long Rice(Subframe subframe, int blockSize, int predictorOrder)
    {
        var residual = subframe.Residual;
        var finest = MaxPartitionOrder;
        while (finest > 0 && (blockSize % (1 << finest) != 0 || (blockSize >> finest) <= predictorOrder)) finest--;
        var sums = new ulong[1 << finest];
        var at = 0;
        for (var p = 0; p < sums.Length; p++)
        {
            var count = (blockSize >> finest) - (p == 0 ? predictorOrder : 0);
            ulong sum = 0;
            for (var i = 0; i < count; i++)
            {
                var r = residual[at + i];
                sum += (uint)((r << 1) ^ (r >> 31));
            }
            sums[p] = sum;
            at += count;
        }

        long bestBits = long.MaxValue;
        for (var order = finest; order >= 0; order--)
        {
            var parts = 1 << order;
            var parameters = new int[parts];
            long bits = 2 + 4;
            for (var p = 0; p < parts; p++)
            {
                var count = (blockSize >> order) - (p == 0 ? predictorOrder : 0);
                var (k, partBits) = BestParameter(count, sums[p]);
                parameters[p] = k;
                bits += partBits;
            }
            if (bits < bestBits)
            {
                bestBits = bits;
                subframe.PartitionOrder = order;
                subframe.Parameters = parameters;
            }
            // The next coarser partitions are pairs of these.
            for (var p = 0; p < parts / 2; p++) sums[p] = sums[2 * p] + sums[2 * p + 1];
        }
        return bestBits;
    }

    /// <summary>The Rice parameter that takes the fewest bits for a partition of <paramref name="count"/> values summing to
    /// <paramref name="sum"/>, and its bits, with the parameter's own five.</summary>
    private static (int K, long Bits) BestParameter(int count, ulong sum)
    {
        if (count == 0) return (0, 5);
        var mean = (double)sum / count;
        var guess = mean < 1 ? 0 : (int)Math.Floor(Math.Log2(mean));
        var best = (K: 0, Bits: long.MaxValue);
        for (var k = Math.Max(0, guess - 1); k <= Math.Min(30, guess + 1); k++)
        {
            var bits = 5 + (long)count * (k + 1) + (long)(sum >> k);
            if (bits < best.Bits) best = (k, bits);
        }
        return best;
    }

    // ---- Writing a subframe ----

    private void Emit(Subframe s, ReadOnlySpan<int> x, int bps)
    {
        frame.Write(0, 1);
        switch (s.Kind)
        {
            case Kind.Constant:
                frame.Write(0b000000, 6);
                frame.Write(0, 1);
                frame.WriteSigned(x[0], bps);
                return;
            case Kind.Verbatim:
                frame.Write(0b000001, 6);
                frame.Write(0, 1);
                foreach (var v in x) frame.WriteSigned(v, bps);
                return;
            case Kind.Fixed:
                frame.Write(0b001000u | (uint)s.Order, 6);
                frame.Write(0, 1);
                for (var i = 0; i < s.Order; i++) frame.WriteSigned(x[i], bps);
                break;
            case Kind.Lpc:
                frame.Write(0b100000u | (uint)(s.Order - 1), 6);
                frame.Write(0, 1);
                for (var i = 0; i < s.Order; i++) frame.WriteSigned(x[i], bps);
                frame.Write(Precision - 1, 4);
                frame.WriteSigned(s.Shift, 5);
                foreach (var c in s.Coefficients) frame.WriteSigned(c, Precision);
                break;
        }

        // The residual: Rice with 4-bit parameters, or Rice2 with 5-bit ones when a parameter needs more than 14.
        var rice2 = s.Parameters.Any(k => k > 14);
        frame.Write(rice2 ? 1u : 0u, 2);
        frame.Write((uint)s.PartitionOrder, 4);
        var at = 0;
        var blockSize = x.Length;
        for (var p = 0; p < s.Parameters.Length; p++)
        {
            var count = (blockSize >> s.PartitionOrder) - (p == 0 ? s.Order : 0);
            var k = s.Parameters[p];
            frame.Write((uint)k, rice2 ? 5 : 4);
            for (var i = 0; i < count; i++) frame.WriteRice(s.Residual[at + i], k);
            at += count;
        }
    }
}
