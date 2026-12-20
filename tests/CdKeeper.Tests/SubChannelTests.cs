using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.Tests;

/// <summary>The Q sub-channel: frames written as a disc holds them and read back, and garbled ones turned away.</summary>
public sealed class SubChannelTests
{
    private static byte[] Frame(QFrame frame, int sector)
    {
        var q = new byte[SubChannel.Bytes];
        SubChannel.Write(q, frame, sector);
        return q;
    }

    [Fact]
    public void Each_kind_of_frame_reads_back_as_written()
    {
        Assert.Equal(new QFrame(1, 12, 1, null), SubChannel.Read(Frame(new QFrame(1, 12, 1, null), 5000)));
        Assert.Equal("0123456789012", SubChannel.Read(Frame(new QFrame(2, 0, 0, "0123456789012"), 5001))!.Value.Code);
        Assert.Equal("GBAAA9700001", SubChannel.Read(Frame(new QFrame(3, 0, 0, "GBAAA9700001"), 5002))!.Value.Code);
        Assert.Equal("USZ1Z2612345", SubChannel.Read(Frame(new QFrame(3, 0, 0, "USZ1Z2612345"), 5002))!.Value.Code);
        Assert.True(SubChannel.Sound(Frame(new QFrame(1, 12, 1, null), 5000), 5000));
    }

    [Fact]
    public void A_frame_with_a_wrong_CRC_or_from_elsewhere_on_the_disc_isnt_taken()
    {
        var q = Frame(new QFrame(1, 3, 1, null), 20000);
        Assert.True(SubChannel.Sound(q, 20000));
        Assert.True(SubChannel.Sound(q, 20000 + SubChannel.Drift));
        Assert.False(SubChannel.Sound(q, 20000 + SubChannel.Drift + 1));
        var garbled = (byte[])q.Clone();
        garbled[1] = 0x15;    // track 15
        Assert.False(SubChannel.Sound(garbled, 20000));
        // Drives that send no CRC: the frame's place is what's checked.
        garbled[10] = garbled[11] = 0;
        Assert.True(SubChannel.Sound(garbled, 20000));
        Assert.False(SubChannel.Sound(garbled, 40000));

        var codes = new SubChannelCodes();
        var good = Frame(new QFrame(1, 3, 1, null), 20000);
        var wrongPlace = Frame(new QFrame(1, 15, 1, null), 149536);
        codes.Add(good, 20000);
        codes.Add(wrongPlace, 1135);
        Assert.Equal(new Dictionary<(int, int), int> { [(3, 1)] = 20000 }, codes.Indexes);
    }

    [Fact]
    public void A_code_counts_once_read_the_same_twice()
    {
        var codes = new SubChannelCodes();
        codes.Add(Frame(new QFrame(1, 1, 1, null), 0), 0);
        codes.Add(Frame(new QFrame(2, 0, 0, "0123456789012"), 1), 1);
        codes.Add(Frame(new QFrame(3, 0, 0, "GBAAA9700001"), 2), 2);
        Assert.Null(codes.Catalog);
        Assert.Empty(codes.Isrcs);
        codes.Add(Frame(new QFrame(2, 0, 0, "0123456789012"), 101), 101);
        codes.Add(Frame(new QFrame(3, 0, 0, "GBAAA9700001"), 102), 102);
        Assert.Equal("0123456789012", codes.Catalog);
        Assert.Equal("GBAAA9700001", codes.Isrcs[1]);
    }
}
