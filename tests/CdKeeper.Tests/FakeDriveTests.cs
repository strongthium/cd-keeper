using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.Tests;

/// <summary>The made-up drive and disc that every later test reads from: they have to behave as a real drive and disc
/// do, and the same way every time.</summary>
public sealed class FakeDriveTests
{
    private static byte[] ReadAll(ICdDrive drive, int sector, int count)
    {
        var audio = new byte[count * Cd.SectorBytes];
        drive.Read(sector, count, audio, []);
        return audio;
    }

    [Fact]
    public void A_disc_has_the_tracks_and_lengths_it_was_made_with()
    {
        var disc = FakeDisc.OfLengths(214, 200.5, 3);
        Assert.Equal([0, 16050, 31088], disc.Layout.Tracks.Select(t => t.Start));
        Assert.Equal(31313, disc.Layout.LeadOut);
        Assert.Equal(16050, disc.Layout.End(0));
        Assert.Equal(31313, disc.Layout.AudioEnd);
        Assert.Equal("03:34:00", Cd.Msf(16050));
    }

    [Fact]
    public void An_Enhanced_CDs_audio_ends_before_the_gap_to_its_data()
    {
        var layout = new DiscLayout([new TrackEntry(1, 0), new TrackEntry(2, 15000), new TrackEntry(3, 41400, Audio: false)], 60000);
        Assert.Equal(30000, layout.End(1));
        Assert.Equal(30000, layout.AudioEnd);
        Assert.Equal(2, layout.AudioTracks.Count());
        Assert.True(layout.Tracks[2].Data);
    }

    [Fact]
    public void Reading_gives_the_same_audio_every_time_and_differs_between_discs()
    {
        var drive = new FakeDrive("F:");
        drive.Insert(FakeDisc.OfLengths(30, 30));
        var first = ReadAll(drive, 100, 20);
        Assert.Equal(first, ReadAll(drive, 100, 20));
        Assert.Contains(first, b => b != 0);
        drive.Insert(FakeDisc.Seeded(2, 30, 30));
        Assert.NotEqual(first, ReadAll(drive, 100, 20));
        // Two reads that meet are the same as one across them.
        drive.Insert(FakeDisc.OfLengths(30, 30));
        Assert.Equal(first, (byte[])[.. ReadAll(drive, 100, 10), .. ReadAll(drive, 110, 10)]);
    }

    [Fact]
    public void A_read_offset_moves_the_audio_by_that_many_samples()
    {
        var disc = FakeDisc.OfLengths(30);
        var straight = new FakeDrive("F:");
        straight.Insert(disc);
        var late = new FakeDrive("G:") { ReadOffset = 6 };
        late.Insert(disc);
        var a = ReadAll(straight, 200, 2);
        var b = ReadAll(late, 200, 2);
        Assert.NotEqual(a, b);
        // It reads 6 samples early: what it sends at sample n is the disc's n - 6.
        Assert.Equal(a.AsSpan(0, a.Length - 6 * 4).ToArray(), b.AsSpan(6 * 4).ToArray());
    }

    [Fact]
    public void Bad_sectors_fail_or_come_back_wrong_with_C2_errors_as_they_were_told()
    {
        var drive = new FakeDrive("F:");
        drive.Insert(FakeDisc.OfLengths(30));
        var good = ReadAll(drive, 500, 1);
        drive.Insert(FakeDisc.OfLengths(30));
        drive.Unreadable.Add(10);
        drive.FailsFirst[20] = 2;
        drive.WrongFirst[500] = 1;
        drive.AlwaysWrong.Add(600);

        Assert.Equal(10, Assert.Throws<DriveReadException>(() => ReadAll(drive, 8, 4)).Sector);
        Assert.Throws<DriveReadException>(() => ReadAll(drive, 20, 1));
        Assert.Throws<DriveReadException>(() => ReadAll(drive, 20, 1));
        ReadAll(drive, 20, 1);
        Assert.Equal(3, drive.ReadsOf(20));

        var audio = new byte[Cd.SectorBytes];
        var c2 = new byte[Cd.C2Bytes];
        drive.Read(500, 1, audio, c2);
        Assert.NotEqual(good, audio);
        Assert.Contains(c2, b => b != 0);
        drive.Read(500, 1, audio, c2, fresh: true);
        Assert.Equal(good, audio);
        Assert.DoesNotContain(c2, b => b != 0);

        // Wrong the same way each time, with nothing to say so: only a checksum finds it.
        drive.Read(600, 1, audio, c2);
        var once = audio.ToArray();
        drive.Read(600, 1, audio, c2);
        Assert.Equal(once, audio);
        Assert.DoesNotContain(c2, b => b != 0);
    }

    [Fact]
    public void Putting_a_disc_in_and_ejecting_it_say_so()
    {
        var drive = new FakeDrive("F:");
        var changes = 0;
        drive.MediaChanged += (_, _) => changes++;
        Assert.Null(drive.ReadLayout());
        Assert.Throws<DriveReadException>(() => ReadAll(drive, 0, 1));
        drive.Insert(FakeDisc.OfLengths(30));
        Assert.NotNull(drive.ReadLayout());
        drive.Eject();
        Assert.True(drive.Ejected);
        Assert.Null(drive.ReadLayout());
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Reads_outside_the_disc_or_bigger_than_the_drive_takes_are_refused()
    {
        var drive = new FakeDrive("F:") { MaxSectorsPerRead = 4 };
        drive.Insert(FakeDisc.OfLengths(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReadAll(drive, 0, 5));
        Assert.Throws<DriveReadException>(() => ReadAll(drive, 74, 2));
        Assert.Throws<DriveReadException>(() => ReadAll(drive, -1, 1));
        ReadAll(drive, 71, 4);
    }
}
