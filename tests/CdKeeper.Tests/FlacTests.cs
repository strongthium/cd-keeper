using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Flac;

namespace Strongthium.CdKeeper.Tests;

/// <summary>CD Keeper's own FLAC encoder and decoder: whatever goes in has to come out the same, bit for bit.</summary>
public sealed class FlacTests
{
    private static byte[] Encode(byte[] audio, IReadOnlyList<MetadataBlock>? metadata = null, int pieces = 1)
    {
        using var output = new MemoryStream();
        using (var encoder = new FlacEncoder(output, metadata ?? []))
        {
            var size = audio.Length / pieces / 4 * 4;
            for (var at = 0; at < audio.Length; at += Math.Max(size, 4))
                encoder.Write(audio.AsSpan(at, Math.Min(Math.Max(size, 4), audio.Length - at)));
        }
        return output.ToArray();
    }

    private static byte[] Samples(int count, Func<int, (int Left, int Right)> sample)
    {
        var audio = new byte[count * 4];
        for (var i = 0; i < count; i++)
        {
            var (l, r) = sample(i);
            BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 4), (short)Math.Clamp(l, short.MinValue, short.MaxValue));
            BinaryPrimitives.WriteInt16LittleEndian(audio.AsSpan(i * 4 + 2), (short)Math.Clamp(r, short.MinValue, short.MaxValue));
        }
        return audio;
    }

    private static byte[] DiscAudio(double seconds)
    {
        var disc = FakeDisc.OfLengths(seconds);
        var audio = new byte[disc.Layout.LeadOut * Cd.SectorBytes];
        for (var s = 0; s < disc.Layout.LeadOut; s++) disc.Sector(s, 0, audio.AsSpan(s * Cd.SectorBytes, Cd.SectorBytes));
        return audio;
    }

    public static TheoryData<string> Signals => new() { "disc", "silence", "constant", "noise", "extremes", "short", "one", "none", "steps" };

    private static byte[] Signal(string name)
    {
        var random = new Random(3);
        return name switch
        {
            "disc" => DiscAudio(3),
            "silence" => new byte[10_000 * 4],
            "constant" => Samples(9000, _ => (1234, -4321)),
            "noise" => Samples(12_000, _ => (random.Next(short.MinValue, short.MaxValue + 1), random.Next(short.MinValue, short.MaxValue + 1))),
            // Left and right as far apart as they go: the side channel needs all 17 bits.
            "extremes" => Samples(8192 + 77, i => i % 2 == 0 ? (short.MaxValue, short.MinValue) : (short.MinValue, short.MaxValue)),
            "short" => Samples(100, i => ((int)(8000 * Math.Sin(i / 7.0)), (int)(8000 * Math.Cos(i / 9.0)))),
            "one" => Samples(1, _ => (-1, 1)),
            "none" => [],
            "steps" => Samples(20_000, i => ((i / 300 % 7 - 3) * 9000, (i / 500 % 5 - 2) * 12000)),
            _ => throw new ArgumentException(name),
        };
    }

    [Theory]
    [MemberData(nameof(Signals))]
    public void What_goes_in_comes_out_the_same(string name)
    {
        var audio = Signal(name);
        var flac = Encode(audio, pieces: 3);
        var decoder = new FlacDecoder(flac);
        Assert.Equal(44100, decoder.Info.SampleRate);
        Assert.Equal(2, decoder.Info.Channels);
        Assert.Equal(16, decoder.Info.BitsPerSample);
        Assert.Equal(audio.Length / 4, decoder.Info.Samples);
        Assert.Equal(MD5.HashData(audio), decoder.Info.Md5);
        Assert.Equal(audio, decoder.DecodeAll());
    }

    [Fact]
    public void Music_comes_out_smaller_and_silence_almost_nothing()
    {
        var music = DiscAudio(10);
        var flac = Encode(music);
        Assert.True(flac.Length < music.Length * 0.8, $"{flac.Length:N0} of {music.Length:N0} bytes");
        var silence = new byte[44100 * 10 * 4];
        Assert.True(Encode(silence).Length < 2000);
    }

    [Fact]
    public void A_damaged_file_is_found_out()
    {
        var audio = DiscAudio(2);
        var flac = Encode(audio);
        var damaged = (byte[])flac.Clone();
        damaged[^200] ^= 0x10;
        Assert.Throws<InvalidDataException>(() => new FlacDecoder(damaged).DecodeAll());
        Assert.Throws<InvalidDataException>(() => new FlacDecoder("RIFF0000WAVEfmt "u8.ToArray().Concat(new byte[40]).ToArray()));
    }

    [Fact]
    public void Tags_and_the_cover_are_kept_with_room_to_grow()
    {
        var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 2, 0x58, 0, 0, 1, 0x2C, 8, 2, 0, 0, 0 };
        var metadata = new[]
        {
            MetadataBlock.VorbisComment("Strongthium CD Keeper", [("TITLE", "Song One"), ("ARTISTS", "Ada Band"), ("ARTISTS", "Bea Singer"), ("ALBUM", "Café Album"), ("GENRE", "")]),
            MetadataBlock.Picture(png),
            MetadataBlock.Padding(8192),
        };
        var flac = Encode(DiscAudio(1), metadata);
        var decoder = new FlacDecoder(flac);
        var comment = decoder.Metadata.Single(b => b.Type == MetadataBlock.VorbisCommentType);
        var tags = MetadataBlock.ReadVorbisComment(comment.Data, out var vendor);
        Assert.Equal("Strongthium CD Keeper", vendor);
        Assert.Equal([("TITLE", "Song One"), ("ARTISTS", "Ada Band"), ("ARTISTS", "Bea Singer"), ("ALBUM", "Café Album")], tags);
        var picture = decoder.Metadata.Single(b => b.Type == MetadataBlock.PictureType).Data;
        Assert.Equal(3, BinaryPrimitives.ReadInt32BigEndian(picture));
        Assert.Equal("image/png", System.Text.Encoding.ASCII.GetString(picture, 8, 9));
        Assert.Equal(600, BinaryPrimitives.ReadInt32BigEndian(picture.AsSpan(8 + 9 + 4)));
        Assert.Equal(300, BinaryPrimitives.ReadInt32BigEndian(picture.AsSpan(8 + 9 + 8)));
        Assert.Equal(24, BinaryPrimitives.ReadInt32BigEndian(picture.AsSpan(8 + 9 + 12)));
        Assert.Equal(8192, decoder.Metadata.Single(b => b.Type == MetadataBlock.PaddingType).Data.Length);
    }

    [Fact]
    public void A_JPEGs_size_is_read_from_its_frame_header()
    {
        // SOI, an APP0 of 16 bytes, then SOF0: precision 8, height 500, width 400, 3 components.
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, .. new byte[14], 0xFF, 0xC0, 0, 17, 8, 0x01, 0xF4, 0x01, 0x90, 3, .. new byte[9]];
        Assert.Equal(("image/jpeg", 400, 500, 24), ImageInfo.Of(jpeg));
    }

    [Fact]
    public void Encoding_is_well_over_real_time()
    {
        // The encoder's own time on the processor, not the clock's: the other tests run at the same time, and on a PC with
        // few processors the clock counts their work too.
        var audio = DiscAudio(30);
        var before = ProcessorTime();
        Encode(audio);
        var speed = 30 / (ProcessorTime() - before).TotalSeconds;
        // In a Debug build, as the tests run; a Release build is about five times as fast.
        Assert.True(speed > 10, $"{speed:0}x real time");
    }

    /// <summary>How long this thread has run on a processor.</summary>
    private static TimeSpan ProcessorTime()
    {
        Assert.True(GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user));
        return TimeSpan.FromTicks(kernel + user);
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(nint thread, out long created, out long exited, out long kernel, out long user);
}
