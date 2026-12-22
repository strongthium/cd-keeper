using System.Diagnostics;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Reading;

namespace Strongthium.CdKeeper.Tests;

/// <summary>Reading a disc's audio from the made-up drive: what comes out has to be the disc's own samples, whatever the
/// drive's offset, and whatever it read wrong at first.</summary>
public sealed class RipperTests
{
    private static (FakeDrive Drive, FakeDisc Disc, DiscInfo Info) Make(double[] lengths, int offset = 0, Action<FakeDrive>? setUp = null, string? catalog = null,
        Dictionary<int, string>? isrcs = null)
    {
        var plain = FakeDisc.OfLengths(lengths);
        var disc = new FakeDisc(plain.Layout) { Catalog = catalog, Isrcs = isrcs ?? [] };
        var drive = new FakeDrive("F:") { ReadOffset = offset };
        setUp?.Invoke(drive);
        drive.Insert(disc);
        return (drive, disc, DiscReading.Read(drive)!);
    }

    /// <summary>The disc's own audio from sample <paramref name="first"/>, as a perfect drive with no offset gives it.</summary>
    private static byte[] Truth(FakeDisc disc, long first, int samples)
    {
        var sectors = new byte[((samples + Cd.SamplesPerSector * 2) / Cd.SamplesPerSector + 1) * Cd.SectorBytes];
        var firstSector = (int)(first / Cd.SamplesPerSector);
        for (var s = 0; s < sectors.Length / Cd.SectorBytes; s++) disc.Sector(firstSector + s, 0, sectors.AsSpan(s * Cd.SectorBytes, Cd.SectorBytes));
        return sectors.AsSpan((int)(first - (long)firstSector * Cd.SamplesPerSector) * 4, samples * 4).ToArray();
    }

    private static DiscRip Rip(ICdDrive drive, DiscInfo info, ReadOptions options, string? workFile = null) =>
        DiscRipper.Read(drive, info, options, workFile, cancel: TestContext.Current.CancellationToken);

    private static byte[] Taken(DiscRip rip, long first, int samples)
    {
        var into = new byte[samples * 4];
        rip.Samples(first, into);
        return into;
    }

    [Fact]
    public void A_clean_disc_read_once_is_the_discs_own_audio()
    {
        var (drive, disc, info) = Make([3, 2]);
        using var rip = Rip(drive, info, new ReadOptions());
        var total = (int)((long)disc.Layout.LeadOut * Cd.SamplesPerSector);
        Assert.Equal(Truth(disc, 0, total), Taken(rip, 0, total));
        Assert.All(Enumerable.Range(0, disc.Layout.LeadOut), s => Assert.Equal(SectorState.Read, rip.State(s)));
        Assert.Equal(1, drive.ReadsOf(100));
        Assert.Equal(0, rip.Rereads);
        Assert.False(rip.ReadTwice);
        Assert.Equal(0, drive.SpeedAsked);   // its fastest
        Assert.True(rip.Speed > 0);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(-30)]
    [InlineData(700)]
    [InlineData(-1200)]
    public void The_read_offset_is_corrected_with_silence_where_the_drive_cant_reach(int offset)
    {
        var (drive, disc, info) = Make([3, 2], offset);
        using var rip = Rip(drive, info, new ReadOptions { ReadOffset = offset });
        var total = (int)((long)disc.Layout.LeadOut * Cd.SamplesPerSector);
        var reach = Math.Abs(offset);
        var taken = Taken(rip, 0, total);
        var truth = Truth(disc, 0, total);
        if (offset > 0)
        {
            // The drive reads early: the last samples would be past the lead-out, which it can't read.
            Assert.Equal(truth.AsSpan(0, (total - reach) * 4).ToArray(), taken.AsSpan(0, (total - reach) * 4).ToArray());
            Assert.All(taken.AsSpan((total - reach) * 4).ToArray(), b => Assert.Equal(0, b));
        }
        else
        {
            // The drive reads late: the first samples would be before the disc's first sector.
            Assert.Equal(truth.AsSpan(reach * 4).ToArray(), taken.AsSpan(reach * 4).ToArray());
            Assert.All(taken.AsSpan(0, reach * 4).ToArray(), b => Assert.Equal(0, b));
        }
    }

    [Fact]
    public void Sectors_read_wrong_with_C2_errors_or_not_at_first_are_read_again_until_two_reads_agree()
    {
        var (drive, disc, info) = Make([3], setUp: d =>
        {
            d.WrongFirst[50] = 1;
            d.WrongFirst[51] = 3;
            d.FailsFirst[120] = 2;
        });
        using var rip = Rip(drive, info, new ReadOptions());
        foreach (var sector in new[] { 50, 51, 120 }) Assert.Equal(SectorState.Fixed, rip.State(sector));
        Assert.Equal(SectorState.Read, rip.State(49));
        var total = disc.Layout.LeadOut * Cd.SamplesPerSector;
        Assert.Equal(Truth(disc, 0, total), Taken(rip, 0, total));
        Assert.Equal(3, drive.ReadsOf(50));                // the wrong read, then two that agree
        Assert.Equal(3 + 2, drive.ReadsOf(51));             // wrong three times (the first pass is one), then two that agree
        Assert.Empty(rip.Unverified);
    }

    [Fact]
    public void A_sector_that_never_reads_is_given_up_on_as_silence_after_the_tries()
    {
        var (drive, _, info) = Make([3], setUp: d => d.Unreadable.Add(60));
        using var rip = Rip(drive, info, new ReadOptions { RereadLimit = 5 });
        Assert.Equal(SectorState.Unverified, rip.State(60));
        Assert.Equal([60], rip.Unverified);
        Assert.Equal(SectorState.Read, rip.State(59));
        Assert.Equal(SectorState.Read, rip.State(61));
        Assert.Equal(1 + 1 + 5, drive.ReadsOf(60));          // in its batch, on its own, then the five tries
        Assert.All(Taken(rip, 60L * Cd.SamplesPerSector, Cd.SamplesPerSector), b => Assert.Equal(0, b));
    }

    [Fact]
    public void A_sector_that_always_comes_back_the_same_with_errors_isnt_read_until_the_tries_run_out()
    {
        var (drive, disc, info) = Make([6], setUp: d => d.AlwaysWithErrors.UnionWith([60, 61, 62]));
        using var rip = Rip(drive, info, new ReadOptions());
        Assert.Equal([60, 61, 62], rip.Unverified);
        Assert.Equal(1 + 5, drive.ReadsOf(61));
        // What it gave is kept, not silence, and the drive is back at its fastest.
        Assert.Equal(Truth(disc, 60L * Cd.SamplesPerSector, 3 * Cd.SamplesPerSector), Taken(rip, 60L * Cd.SamplesPerSector, 3 * Cd.SamplesPerSector));
        Assert.Equal(0, drive.SpeedAsked);
    }

    [Fact]
    public void A_sector_read_wrong_the_same_way_every_time_isnt_found_by_reading_and_needs_a_checksum()
    {
        var (drive, _, info) = Make([3], setUp: d => d.AlwaysWrong.Add(70));
        using (var rip = Rip(drive, info, new ReadOptions()))
            Assert.Equal(SectorState.Read, rip.State(70));
        drive.Insert(drive.Disc);
        using (var rip = Rip(drive, info, new ReadOptions { Secure = true }))
            Assert.Equal(SectorState.Secure, rip.State(70));
    }

    [Fact]
    public void Secure_reading_reads_every_sector_twice_and_finds_what_differs()
    {
        // A drive without C2 bits: only a second read finds a sector read wrong.
        var (drive, disc, info) = Make([3], setUp: d => d.WrongFirst[40] = 1);
        var noC2 = new FakeDrive("G:") { SupportsC2 = false };
        noC2.WrongFirst[40] = 1;
        noC2.Insert(disc);
        using (var once = Rip(noC2, info, new ReadOptions()))
            Assert.Equal(SectorState.Read, once.State(40));
        noC2.Insert(disc);
        noC2.WrongFirst[40] = 1;
        using var rip = Rip(noC2, info, new ReadOptions { Secure = true });
        Assert.True(rip.ReadTwice);
        Assert.Equal(SectorState.Fixed, rip.State(40));
        Assert.Equal(SectorState.Secure, rip.State(41));
        Assert.Equal(2, noC2.ReadsOf(41));
        var total = disc.Layout.LeadOut * Cd.SamplesPerSector;
        Assert.Equal(Truth(disc, 0, total), Taken(rip, 0, total));
    }

    [Fact]
    public void The_catalog_number_and_ISRCs_come_from_the_sub_channel_read_with_the_audio()
    {
        var (drive, _, info) = Make([5, 5], catalog: "0123456789012", isrcs: new() { [1] = "GBAAA9700001", [2] = "GBAAA9700002" });
        Assert.Null(info.Catalog);   // not asked for: too slow on a real drive
        using var rip = Rip(drive, info, new ReadOptions());
        Assert.Equal("0123456789012", rip.Codes.Catalog);
        Assert.Equal(new Dictionary<int, string> { [1] = "GBAAA9700001", [2] = "GBAAA9700002" }, rip.Codes.Isrcs);
        Assert.Equal(0, rip.Codes.Indexes[(1, 1)]);
        Assert.Equal(375, rip.Codes.Indexes[(2, 1)]);
    }

    [Fact]
    public void A_drive_without_the_sub_channel_still_reads_the_audio()
    {
        var (_, disc, info) = Make([3], catalog: "0123456789012");
        var drive = new FakeDrive("G:") { SupportsQ = false };
        drive.Insert(disc);
        using var rip = Rip(drive, info, new ReadOptions());
        Assert.Null(rip.Codes.Catalog);
        var total = disc.Layout.LeadOut * Cd.SamplesPerSector;
        Assert.Equal(Truth(disc, 0, total), Taken(rip, 0, total));
    }

    [Fact]
    public void Re_reading_stops_when_the_discs_time_runs_out()
    {
        var (drive, _, info) = Make([3], setUp: d =>
        {
            d.WrongFirst[10] = int.MaxValue;
            d.WrongFirst[20] = int.MaxValue;
        });
        using var rip = Rip(drive, info, new ReadOptions { RereadTime = TimeSpan.Zero });
        Assert.Equal([10, 20], rip.Unverified);
        Assert.Equal(1, drive.ReadsOf(10));
    }

    [Fact]
    public void A_data_track_isnt_read_as_audio()
    {
        var layout = new DiscLayout([new TrackEntry(1, 0), new TrackEntry(2, 225), new TrackEntry(3, 450 + DiscLayout.SessionGap, Audio: false)], 450 + DiscLayout.SessionGap + 300);
        var drive = new FakeDrive("F:");
        drive.Insert(new FakeDisc(layout));
        var info = DiscReading.Read(drive)!;
        using var rip = Rip(drive, info, new ReadOptions());
        Assert.Equal([(0, 450)], rip.Ranges);
        Assert.Equal(0, drive.ReadsOf(450 + DiscLayout.SessionGap));
    }

    [Fact]
    public void Reading_can_be_stopped()
    {
        var (drive, _, info) = Make([30]);
        drive.SectorTime = TimeSpan.FromMilliseconds(1);
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        Assert.ThrowsAny<OperationCanceledException>(() => DiscRipper.Read(drive, info, new ReadOptions(), cancel: stop.Token));
    }

    [Fact]
    public async Task Two_drives_read_their_own_discs_at_the_same_time()
    {
        var (first, firstDisc, firstInfo) = Make([2]);
        var second = new FakeDrive("G:");
        var secondDisc = FakeDisc.Seeded(7, 2);
        second.Insert(secondDisc);
        var secondInfo = DiscReading.Read(second)!;
        first.SectorTime = second.SectorTime = TimeSpan.FromMilliseconds(4);

        var alone = Stopwatch.StartNew();
        Rip(first, firstInfo, new ReadOptions()).Dispose();
        var one = alone.Elapsed;

        var both = Stopwatch.StartNew();
        var a = Task.Run(() => Rip(first, firstInfo, new ReadOptions()));
        var b = Task.Run(() => Rip(second, secondInfo, new ReadOptions()));
        await Task.WhenAll(a, b);
        var together = both.Elapsed;
        using var ripA = await a;
        using var ripB = await b;

        // Together they take about as long as one alone, not twice as long.
        Assert.True(together < one * 1.6, $"one {one.TotalMilliseconds:0} ms, both {together.TotalMilliseconds:0} ms");
        var samples = 150 * Cd.SamplesPerSector;
        Assert.Equal(Truth(firstDisc, 0, samples), Taken(ripA, 0, samples));
        Assert.Equal(Truth(secondDisc, 0, samples), Taken(ripB, 0, samples));
        Assert.NotEqual(Taken(ripA, 0, samples), Taken(ripB, 0, samples));
    }

    [Fact]
    public void The_work_file_holds_the_audio_and_goes_when_the_read_is_closed()
    {
        var folder = WorkFolder.Make("rip");
        var path = Path.Combine(folder, ".cd-keeper", "F.audio");
        var (drive, disc, info) = Make([2]);
        using (var rip = Rip(drive, info, new ReadOptions(), path))
        {
            Assert.True(File.Exists(path));
            Assert.Equal((long)disc.Layout.LeadOut * Cd.SectorBytes, new FileInfo(path).Length);
            var samples = 100 * Cd.SamplesPerSector;
            Assert.Equal(Truth(disc, 0, samples), Taken(rip, 0, samples));
        }
        Assert.False(File.Exists(path));
        Directory.Delete(folder, recursive: true);
    }
}

/// <summary>Where the sub-channel is asked for: only at each track's start and end, where what's needed from it is.</summary>
public sealed class SubChannelWindowTests
{
    [Fact]
    public void The_sub_channel_is_asked_for_only_at_each_tracks_first_and_last_five_seconds()
    {
        var disc = new FakeDisc(FakeDisc.OfLengths(60, 60).Layout) { Catalog = "0123456789012", Isrcs = new Dictionary<int, string> { [1] = "GBAAA9700001", [2] = "GBAAA9700002" } };
        var drive = new FakeDrive("F:");
        drive.Insert(disc);
        var info = DiscReading.Read(drive)!;
        using var rip = DiscRipper.Read(drive, info, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        // Four five-second windows of 375 sectors, rounded up to whole reads of 26 sectors: not the 9,000 of the disc.
        Assert.InRange(drive.SectorsWithQ, 4 * DiscRipper.QWindow, 4 * DiscRipper.QWindow + 4 * 26);
        Assert.Equal("0123456789012", rip.Codes.Catalog);
        Assert.Equal(2, rip.Codes.Isrcs.Count);
        Assert.Equal(4500, rip.Codes.Indexes[(2, 1)]);
    }
}

/// <summary>A drive that reads the end of the disc wrong in batches.</summary>
public sealed class DiscEndTests
{
    [Fact]
    public void The_end_of_the_disc_is_read_a_sector_at_a_time()
    {
        var disc = FakeDisc.OfLengths(10);
        var drive = new FakeDrive("F:") { WrongToTheEnd = true };
        drive.Insert(disc);
        var info = DiscReading.Read(drive)!;
        using var rip = DiscRipper.Read(drive, info, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        var total = disc.Layout.LeadOut * Cd.SamplesPerSector;
        var taken = new byte[total * 4];
        rip.Samples(0, taken);
        var truth = new byte[disc.Layout.LeadOut * Cd.SectorBytes];
        for (var s = 0; s < disc.Layout.LeadOut; s++) disc.Sector(s, 0, truth.AsSpan(s * Cd.SectorBytes, Cd.SectorBytes));
        Assert.Equal(truth, taken);
        Assert.Equal(1, drive.ReadsOf(disc.Layout.LeadOut - 1));
    }
}
