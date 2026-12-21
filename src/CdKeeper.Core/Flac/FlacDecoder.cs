using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Strongthium.CdKeeper.Flac;

/// <summary>A FLAC file's STREAMINFO: what the audio is, how much there is, and the MD5 of it all.</summary>
public sealed record StreamInfo(int SampleRate, int Channels, int BitsPerSample, long Samples, byte[] Md5);

/// <summary>
/// Decodes FLAC, written here from FLAC's published format: every frame's CRCs are checked, and the decoded audio's MD5
/// against STREAMINFO's. CD Keeper decodes each file it writes, to compare it with the disc's audio before keeping it.
/// It reads any FLAC of 16-bit audio, in any block size, channel layout and predictor, not only CD Keeper's own.
/// </summary>
public sealed class FlacDecoder
{
    private readonly byte[] file;
    private int at;

    public StreamInfo Info { get; }
    public List<MetadataBlock> Metadata { get; } = [];

    /// <summary>Where the first frame starts.</summary>
    public int AudioStart { get; }

    public FlacDecoder(byte[] file)
    {
        this.file = file;
        if (file.Length < 42 || !file.AsSpan(0, 4).SequenceEqual("fLaC"u8)) throw new InvalidDataException("This isn't a FLAC file.");
        at = 4;
        StreamInfo? info = null;
        bool last;
        do
        {
            if (at + 4 > file.Length) throw new InvalidDataException("The FLAC file ends in its metadata.");
            last = (file[at] & 0x80) != 0;
            var type = file[at] & 0x7F;
            var length = file[at + 1] << 16 | file[at + 2] << 8 | file[at + 3];
            at += 4;
            if (at + length > file.Length) throw new InvalidDataException("The FLAC file ends in its metadata.");
            var data = file.AsSpan(at, length).ToArray();
            at += length;
            if (type == MetadataBlock.StreamInfoType)
            {
                var packed = BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(10));
                info = new StreamInfo((int)(packed >> 44), (int)((packed >> 41) & 7) + 1, (int)((packed >> 36) & 31) + 1, (long)(packed & 0xFFFFFFFFF), data[18..34]);
            }
            else Metadata.Add(new MetadataBlock(type, data));
        }
        while (!last);
        Info = info ?? throw new InvalidDataException("The FLAC file has no STREAMINFO.");
        if (Info.BitsPerSample != 16) throw new InvalidDataException($"The FLAC file's audio is {Info.BitsPerSample}-bit; CD audio is 16-bit.");
        AudioStart = at;
    }

    public static FlacDecoder Open(string path) => new(File.ReadAllBytes(path));

    /// <summary>A FLAC file's tags, read from its metadata alone, without the audio after it.</summary>
    public static List<(string Name, string Value)> ReadTags(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> head = stackalloc byte[4];
        stream.ReadExactly(head);
        if (!head.SequenceEqual("fLaC"u8)) throw new InvalidDataException("This isn't a FLAC file.");
        bool last;
        do
        {
            stream.ReadExactly(head);
            last = (head[0] & 0x80) != 0;
            var length = head[1] << 16 | head[2] << 8 | head[3];
            if ((head[0] & 0x7F) == MetadataBlock.VorbisCommentType)
            {
                var data = new byte[length];
                stream.ReadExactly(data);
                return MetadataBlock.ReadVorbisComment(data, out _);
            }
            stream.Seek(length, SeekOrigin.Current);
        }
        while (!last);
        return [];
    }

    /// <summary>
    /// Decodes all the audio, as 16-bit little-endian samples, the channels interleaved, into <paramref name="into"/>
    /// frame by frame; checks every frame's CRCs and, at the end, the MD5. Throws <see cref="InvalidDataException"/> for
    /// anything wrong.
    /// </summary>
    public void Decode(Action<ReadOnlySpan<byte>> into)
    {
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var position = AudioStart;
        long decoded = 0;
        var buffer = new byte[65536 * 4 * Info.Channels];
        while (position < file.Length && decoded < Info.Samples)
        {
            var (count, next, channels) = Frame(position);
            var bytes = count * channels.Length * 2;
            if (buffer.Length < bytes) buffer = new byte[bytes];
            for (var i = 0; i < count; i++)
                for (var c = 0; c < channels.Length; c++)
                    BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan((i * channels.Length + c) * 2), (short)channels[c][i]);
            md5.AppendData(buffer.AsSpan(0, bytes));
            into(buffer.AsSpan(0, bytes));
            decoded += count;
            position = next;
        }
        if (decoded != Info.Samples) throw new InvalidDataException($"The FLAC file holds {decoded:N0} samples, and says {Info.Samples:N0}.");
        var hash = md5.GetHashAndReset();
        if (Info.Md5.Any(b => b != 0) && !hash.AsSpan().SequenceEqual(Info.Md5)) throw new InvalidDataException("The FLAC file's audio doesn't match its MD5.");
    }

    /// <summary>All the audio at once.</summary>
    public byte[] DecodeAll()
    {
        var all = new byte[Info.Samples * Info.Channels * 2];
        var filled = 0;
        Decode(chunk =>
        {
            chunk.CopyTo(all.AsSpan(filled));
            filled += chunk.Length;
        });
        return all;
    }

    private (int Count, int Next, int[][] Channels) Frame(int start)
    {
        var reader = new BitReader(file, start, file.Length);
        if (reader.Read(14) != 0b11111111111110) throw new InvalidDataException($"No FLAC frame where one should be (byte {start:N0}).");
        reader.Read(1);
        var variable = reader.Read(1) == 1;
        var sizeCode = (int)reader.Read(4);
        var rateCode = (int)reader.Read(4);
        var assignment = (int)reader.Read(4);
        var sampleSizeCode = reader.Read(3);
        reader.Read(1);
        _ = reader.ReadUtf8();
        var count = sizeCode switch
        {
            1 => 192,
            >= 2 and <= 5 => 576 << (sizeCode - 2),
            6 => (int)reader.Read(8) + 1,
            7 => (int)reader.Read(16) + 1,
            >= 8 => 256 << (sizeCode - 8),
            _ => throw new InvalidDataException("A FLAC frame has a reserved block size."),
        };
        if (rateCode == 12) reader.Read(8);
        else if (rateCode is 13 or 14) reader.Read(16);
        if (sampleSizeCode is not (0 or 4)) throw new InvalidDataException("A FLAC frame isn't 16-bit.");
        var headerEnd = reader.BytePosition;
        var crc8 = reader.Read(8);
        if (crc8 != FlacCrc.Crc8(file.AsSpan(start, headerEnd - start))) throw new InvalidDataException($"A FLAC frame's header CRC is wrong (byte {start:N0}).");
        _ = variable;

        var channelCount = assignment <= 7 ? assignment + 1 : 2;
        if (channelCount != Info.Channels) throw new InvalidDataException("A FLAC frame has another number of channels than the file.");
        var channels = new int[channelCount][];
        for (var c = 0; c < channelCount; c++)
        {
            // The side channel takes one bit more.
            var bps = 16 + ((assignment == 8 && c == 1) || (assignment == 9 && c == 0) || (assignment == 10 && c == 1) ? 1 : 0);
            channels[c] = Subframe(reader, count, bps);
        }
        switch (assignment)
        {
            case 8:
                for (var i = 0; i < count; i++) channels[1][i] = channels[0][i] - channels[1][i];
                break;
            case 9:
                for (var i = 0; i < count; i++) channels[0][i] += channels[1][i];
                break;
            case 10:
                for (var i = 0; i < count; i++)
                {
                    var mid = (channels[0][i] << 1) | (channels[1][i] & 1);
                    var side = channels[1][i];
                    channels[0][i] = (mid + side) >> 1;
                    channels[1][i] = (mid - side) >> 1;
                }
                break;
        }
        reader.AlignToByte();
        var end = reader.BytePosition;
        var crc16 = reader.Read(16);
        if (crc16 != FlacCrc.Crc16(file.AsSpan(start, end - start))) throw new InvalidDataException($"A FLAC frame's CRC is wrong (byte {start:N0}).");
        return (count, end + 2, channels);
    }

    private static int[] Subframe(BitReader reader, int count, int bps)
    {
        if (reader.Read(1) != 0) throw new InvalidDataException("A FLAC subframe's first bit isn't zero.");
        var type = (int)reader.Read(6);
        var wasted = 0;
        if (reader.Read(1) == 1)
        {
            wasted = (int)reader.ReadUnary() + 1;
            bps -= wasted;
        }
        var x = new int[count];
        if (type == 0)
        {
            var value = reader.ReadSigned(bps);
            Array.Fill(x, value);
        }
        else if (type == 1)
        {
            for (var i = 0; i < count; i++) x[i] = reader.ReadSigned(bps);
        }
        else if (type is >= 8 and <= 12)
        {
            var order = type - 8;
            for (var i = 0; i < order; i++) x[i] = reader.ReadSigned(bps);
            Residual(reader, x, order);
            for (var i = order; i < count; i++)
            {
                x[i] += order switch
                {
                    0 => 0,
                    1 => x[i - 1],
                    2 => 2 * x[i - 1] - x[i - 2],
                    3 => 3 * x[i - 1] - 3 * x[i - 2] + x[i - 3],
                    _ => 4 * x[i - 1] - 6 * x[i - 2] + 4 * x[i - 3] - x[i - 4],
                };
            }
        }
        else if (type >= 32)
        {
            var order = type - 31;
            for (var i = 0; i < order; i++) x[i] = reader.ReadSigned(bps);
            var precision = (int)reader.Read(4) + 1;
            if (precision == 16) throw new InvalidDataException("A FLAC subframe's coefficient precision is invalid.");
            var shift = reader.ReadSigned(5);
            if (shift < 0) throw new InvalidDataException("A FLAC subframe's shift is negative.");
            var q = new int[order];
            for (var j = 0; j < order; j++) q[j] = reader.ReadSigned(precision);
            Residual(reader, x, order);
            for (var i = order; i < count; i++)
            {
                long sum = 0;
                for (var j = 0; j < order; j++) sum += (long)q[j] * x[i - 1 - j];
                x[i] += (int)(sum >> shift);
            }
        }
        else throw new InvalidDataException($"A FLAC subframe has a reserved type ({type}).");
        if (wasted > 0)
            for (var i = 0; i < count; i++) x[i] <<= wasted;
        return x;
    }

    /// <summary>Reads a residual into <paramref name="x"/> from <paramref name="order"/> on.</summary>
    private static void Residual(BitReader reader, int[] x, int order)
    {
        var method = reader.Read(2);
        if (method > 1) throw new InvalidDataException("A FLAC residual uses a reserved coding.");
        var parameterBits = method == 0 ? 4 : 5;
        var escape = (1 << parameterBits) - 1;
        var partitionOrder = (int)reader.Read(4);
        var parts = 1 << partitionOrder;
        var at = order;
        for (var p = 0; p < parts; p++)
        {
            var count = (x.Length >> partitionOrder) - (p == 0 ? order : 0);
            var k = (int)reader.Read(parameterBits);
            if (k == escape)
            {
                var raw = (int)reader.Read(5);
                for (var i = 0; i < count; i++) x[at++] = reader.ReadSigned(raw);
            }
            else
                for (var i = 0; i < count; i++) x[at++] = reader.ReadRice(k);
        }
    }
}
