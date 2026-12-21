using Strongthium.CdKeeper.Checking;

namespace Strongthium.CdKeeper.Tests;

/// <summary>CRC-32, whole and sliding.</summary>
public sealed class Crc32Tests
{
    [Fact]
    public void It_is_the_CRC_zip_and_PNG_use()
    {
        Assert.Equal(0xCBF43926u, Crc32.Of("123456789"u8));
        Assert.Equal(0u, Crc32.Of([]));
        Assert.Equal(0x414FA339u, Crc32.Of("The quick brown fox jumps over the lazy dog"u8));
        // In pieces, the same as at once.
        var register = Crc32.Update(Crc32.Start, "12345"u8);
        Assert.Equal(0xCBF43926u, Crc32.Finish(Crc32.Update(register, "6789"u8)));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 4)]
    [InlineData(4000, 4)]
    [InlineData(23531, 4)]
    public void A_sliding_window_has_the_CRC_of_what_is_in_it(int window, int step)
    {
        var data = new byte[window + step * 50];
        new Random(7).NextBytes(data);
        var sliding = new Crc32.Sliding(data.AsSpan(0, window), step);
        for (var at = 0; ; at += step)
        {
            Assert.Equal(Crc32.Of(data.AsSpan(at, window)), sliding.Value);
            if (at + window + step > data.Length) break;
            sliding.Slide(data.AsSpan(at, step), data.AsSpan(at + window, step));
        }
    }
}
