using System.Numerics;
using System.Runtime.InteropServices;

namespace Strongthium.CdKeeper.Checking;

/// <summary>What repairing a read came to: the 16-bit words that are wrong (each by its place, twice the sample plus the
/// channel, as the read numbers samples) and what each is to be XORed with; how many of the columns had anything wrong,
/// and in how many of those there was too much of it.</summary>
public sealed record RepairPlan(SortedList<long, ushort> Words, int DamagedColumns, int LostColumns);

/// <summary>
/// Repairing audio with CTDB's repair data, which it keeps for the reads people agree on. The audio CTDB counts (from a
/// stride of 5,880 samples in, to the last whole stride but one) is laid out in rows of 11,760 words, left and right in
/// turn, so a scratch's burst of errors falls on many columns, a few words in each. For each column CTDB has 8 or 16
/// check words of a Reed-Solomon code over GF(2^16) (polynomial 1100Bh): check word j is the sum of the column's words,
/// each times 2^(j * how many rows it is from the last). What differs between the read's check words and CTDB's says
/// which words are wrong, and by what, for up to half as many as there are check words; or up to as many, when it's
/// already known where they are. The arithmetic was worked out from CTDB's data for a disc whose read matched it.
/// </summary>
public static class CtdbRepair
{
    /// <summary>The words in a row: a stride's samples, two words each.</summary>
    public const int Columns = 2 * CtdbCheck.Stride;

    /// <summary>The most check words a column has, in CTDB's data.</summary>
    public const int MostChecks = 16;

    private const int Order = 65535;
    private static readonly ushort[] Powers = new ushort[2 * Order];
    private static readonly int[] Logs = new int[65536];

    static CtdbRepair()
    {
        var x = 1;
        for (var i = 0; i < Order; i++)
        {
            Powers[i] = Powers[i + Order] = (ushort)x;
            Logs[x] = i;
            x <<= 1;
            if (x > 0xFFFF) x ^= 0x1100B;
        }
    }

    /// <summary>The check words a column has in repair data of this many bytes; 0 when it isn't CTDB's.</summary>
    public static int Checks(int bytes) => bytes % (2 * Columns) == 0 && bytes / (2 * Columns) is 8 or 16 ? bytes / (2 * Columns) : 0;

    /// <summary>The first word CTDB counts, and how many rows there are from it.</summary>
    private static (long First, int Rows) Extent(IDiscAudio audio, int shift)
    {
        var (first, end) = CtdbCheck.DiscWindow(audio.Layout);
        return ((first + shift) * 2, (int)Math.Max(0, (end - first) / CtdbCheck.Stride));
    }

    /// <summary>The check words of the audio, <paramref name="shift"/> samples on, as CTDB lays them out: every column's
    /// first, then every column's second, and so on.</summary>
    public static ushort[] CheckWords(IDiscAudio audio, int checks, int shift = 0, CancellationToken cancel = default)
    {
        var (first, rows) = Extent(audio, shift);
        var parts = Math.Max(1, Math.Min(Environment.ProcessorCount, 8));
        var perPart = (rows + parts - 1) / parts;
        var sums = new ushort[parts][];
        Parallel.For(0, parts, new ParallelOptions { CancellationToken = cancel }, part =>
        {
            var from = Math.Min(rows, part * perPart);
            var to = Math.Min(rows, from + perPart);
            var sum = sums[part] = new ushort[checks * Columns];
            var block = new byte[Columns * 2 * 32];
            for (var row = from; row < to; row += 32)
            {
                cancel.ThrowIfCancellationRequested();
                var count = Math.Min(32, to - row);
                audio.Read(first / 2 + (long)row * CtdbCheck.Stride, block.AsSpan(0, count * Columns * 2));
                var words = MemoryMarshal.Cast<byte, ushort>(block.AsSpan());
                for (var r = 0; r < count; r++)
                    for (var j = 0; j < checks; j++)
                        Step(sum.AsSpan(j * Columns, Columns), words.Slice(r * Columns, Columns), j);
            }
            // As far from the last row as the rows after this part put it.
            for (var j = 1; j < checks; j++)
            {
                var power = (int)((long)j * (rows - to) % Order);
                var column = sum.AsSpan(j * Columns, Columns);
                for (var c = 0; c < Columns; c++) column[c] = Times(column[c], power);
            }
        });
        var all = sums[0];
        for (var part = 1; part < parts; part++)
            for (var i = 0; i < all.Length; i++) all[i] ^= sums[part][i];
        return all;
    }

    /// <summary>One row more: each sum times 2^power, and the row's word added. Four doublings at a time, eight or sixteen
    /// columns at once.</summary>
    private static void Step(Span<ushort> sums, ReadOnlySpan<ushort> words, int power)
    {
        var sum = MemoryMarshal.Cast<ushort, Vector<ushort>>(sums);
        var word = MemoryMarshal.Cast<ushort, Vector<ushort>>(words);
        for (var i = 0; i < sum.Length; i++)
        {
            var x = sum[i];
            for (var left = power; left > 0; left -= 4)
            {
                var by = Math.Min(left, 4);
                var over = Vector.ShiftRightLogical(x, 16 - by);
                x = Vector.ShiftLeft(x, by) ^ over ^ Vector.ShiftLeft(over, 1) ^ Vector.ShiftLeft(over, 3) ^ Vector.ShiftLeft(over, 12);
            }
            sum[i] = x ^ word[i];
        }
        for (var i = sum.Length * Vector<ushort>.Count; i < sums.Length; i++) sums[i] = (ushort)(Times(sums[i], power) ^ words[i]);
    }

    /// <summary>
    /// Finds what's wrong with the audio, taken <paramref name="shift"/> samples on, against a pressing's repair data.
    /// <paramref name="suspects"/>, the ranges of samples known to have been read badly, are tried as the places of a
    /// column's errors when there are too many to find without. Nothing is changed: whether the plan is right, the
    /// tracks' CRCs say.
    /// </summary>
    public static RepairPlan Find(IDiscAudio audio, byte[] repairData, int shift, IReadOnlyList<(long First, long End)>? suspects = null, CancellationToken cancel = default)
    {
        var checks = Checks(repairData.Length);
        if (checks == 0) throw new ArgumentException("This isn't CTDB's repair data.", nameof(repairData));
        var (first, rows) = Extent(audio, shift);
        var differences = CheckWords(audio, checks, shift, cancel);
        for (var i = 0; i < differences.Length; i++) differences[i] ^= (ushort)(repairData[2 * i] | repairData[2 * i + 1] << 8);

        // Where each column has words known to be doubtful, by how many rows they are from the last.
        var doubtful = new List<int>?[Columns];
        foreach (var (from, to) in suspects ?? [])
            for (var word = Math.Max(from * 2, first) - first; word < Math.Min(to * 2 - first, (long)rows * Columns); word++)
            {
                var list = doubtful[word % Columns] ??= [];
                if (list.Count <= checks) list.Add(rows - 1 - (int)(word / Columns));
            }

        var words = new SortedList<long, ushort>();
        int damaged = 0, lost = 0;
        Parallel.For(0, Columns, new ParallelOptions { CancellationToken = cancel }, c =>
        {
            Span<ushort> s = stackalloc ushort[checks];
            var any = false;
            for (var j = 0; j < checks; j++) any |= (s[j] = differences[j * Columns + c]) != 0;
            if (!any) return;
            Interlocked.Increment(ref damaged);
            var errors = Solve(s, rows, []);
            if (errors is null && doubtful[c] is { } places && places.Count <= checks) errors = Solve(s, rows, CollectionsMarshal.AsSpan(places));
            if (errors is null)
            {
                Interlocked.Increment(ref lost);
                return;
            }
            lock (words)
                foreach (var (fromLast, value) in errors)
                    if (value != 0) words[first + (long)(rows - 1 - fromLast) * Columns + c] = value;
        });
        return new RepairPlan(words, damaged, lost);
    }

    /// <summary>
    /// The errors of one column: how many rows each is from the last, and what it's to be XORed with; null when there are
    /// more than its check words can say. Berlekamp and Massey's way to the polynomial whose roots are the errors' places,
    /// started from those already known; Chien's search for the roots; and Forney's formula for the values.
    /// </summary>
    internal static List<(int FromLast, ushort Value)>? Solve(ReadOnlySpan<ushort> s, int rows, ReadOnlySpan<int> known)
    {
        var checks = s.Length;
        Span<ushort> places = stackalloc ushort[checks + 2], previous = stackalloc ushort[checks + 2], next = stackalloc ushort[checks + 2];
        places.Clear();
        places[0] = 1;
        for (var k = 0; k < known.Length; k++)
            for (var i = k + 1; i > 0; i--) places[i] ^= Times(places[i - 1], known[k]);
        places.CopyTo(previous);
        var degree = known.Length;
        for (var n = known.Length; n < checks; n++)
        {
            ushort off = 0;
            for (var i = 0; i <= Math.Min(degree, n); i++) off ^= Product(places[i], s[n - i]);
            for (var i = checks + 1; i > 0; i--) previous[i] = previous[i - 1];
            previous[0] = 0;
            if (off == 0) continue;
            for (var i = 0; i < next.Length; i++) next[i] = (ushort)(places[i] ^ Product(off, previous[i]));
            if (2 * degree <= n + known.Length)
            {
                degree = n + 1 + known.Length - degree;
                var inverse = Order - Logs[off];
                for (var i = 0; i < previous.Length; i++) previous[i] = Times(places[i], inverse);
            }
            next.CopyTo(places);
        }
        if (degree == 0 || 2 * degree > checks + known.Length || places[degree] == 0) return null;

        Span<ushort> values = stackalloc ushort[checks];
        for (var i = 0; i < checks; i++)
        {
            ushort v = 0;
            for (var j = 0; j <= Math.Min(i, degree); j++) v ^= Product(places[j], s[i - j]);
            values[i] = v;
        }

        // Each term's power for the place being tried, moved on by its own degree from one place to the next.
        Span<int> terms = stackalloc int[degree + 1];
        for (var i = 0; i <= degree; i++) terms[i] = places[i] == 0 ? -1 : Logs[places[i]];
        var found = new List<(int, ushort)>(degree);
        for (var place = 0; place < rows; place++)
        {
            ushort sum = places[0], slope = 0;
            for (var i = 1; i <= degree; i++)
            {
                if (terms[i] < 0) continue;
                var term = Powers[terms[i]];
                sum ^= term;
                if ((i & 1) != 0) slope ^= term;
                terms[i] -= i;
                if (terms[i] < 0) terms[i] += Order;
            }
            if (sum != 0) continue;
            if (slope == 0) return null;
            ushort value = 0;
            for (var i = checks - 1; i >= 0; i--) value = (ushort)(Times(value, place == 0 ? 0 : Order - place) ^ values[i]);
            // "slope" is the derivative times the place's inverse, so the place itself cancels out.
            found.Add((place, Times(value, Order - Logs[slope])));
            if (found.Count == degree) break;
        }
        return found.Count == degree ? found : null;
    }

    /// <summary>A word times 2^power, the power from 0 to 65,535.</summary>
    private static ushort Times(ushort a, int power) => a == 0 ? (ushort)0 : Powers[Logs[a] + (power == Order ? 0 : power)];

    private static ushort Product(ushort a, ushort b) => a == 0 || b == 0 ? (ushort)0 : Powers[Logs[a] + Logs[b]];

    /// <summary>The repair data of an audio as it is: what CTDB would hold for it. For the tests.</summary>
    public static byte[] DataFor(IDiscAudio audio, int checks = MostChecks) => MemoryMarshal.AsBytes(CheckWords(audio, checks).AsSpan()).ToArray();
}

/// <summary>Audio as it would be with a plan's words put right, to see whether its CRCs then match.</summary>
public sealed class RepairedAudio(IDiscAudio audio, SortedList<long, ushort> words) : IDiscAudio
{
    private readonly long[] places = [.. words.Keys];
    private readonly ushort[] values = [.. words.Values];

    public Drives.DiscLayout Layout => audio.Layout;

    public void Read(long first, Span<byte> into, int shift = 0)
    {
        audio.Read(first, into, shift);
        var start = (first + shift) * 2;
        var at = Array.BinarySearch(places, start);
        if (at < 0) at = ~at;
        for (; at < places.Length && places[at] < start + into.Length / 2; at++)
        {
            var i = (int)(places[at] - start) * 2;
            into[i] ^= (byte)values[at];
            into[i + 1] ^= (byte)(values[at] >> 8);
        }
    }
}
