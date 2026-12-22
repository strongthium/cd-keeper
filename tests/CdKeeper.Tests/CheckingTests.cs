using System.Buffers.Binary;
using System.Net;
using System.Text;
using Strongthium.CdKeeper.Checking;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Reading;

namespace Strongthium.CdKeeper.Tests;

/// <summary>A made-up disc's own audio, as a perfect drive with no offset reads it.</summary>
internal sealed class TruthAudio(FakeDisc disc) : IDiscAudio
{
    public DiscLayout Layout => disc.Layout;

    public void Read(long first, Span<byte> into, int shift = 0)
    {
        var sector = new byte[Cd.SectorBytes];
        var count = into.Length / 4;
        var at = first + shift;
        var i = 0;
        while (i < count)
        {
            var s = (int)Math.Floor((double)(at + i) / Cd.SamplesPerSector);
            var within = (int)(at + i - (long)s * Cd.SamplesPerSector);
            if (s < 0 || s >= disc.Layout.LeadOut) sector.AsSpan().Clear();
            else disc.Sector(s, 0, sector);
            var take = Math.Min(Cd.SamplesPerSector - within, count - i);
            sector.AsSpan(within * 4, take * 4).CopyTo(into[(i * 4)..]);
            i += take;
        }
    }
}

/// <summary>CTDB's and AccurateRip's formats, and checking a disc's audio against CTDB's CRCs.</summary>
public sealed class CheckingTests
{
    /// <summary>The example of the cdtoc crate's documentation: four tracks, as CDTOC 4+96+2D2B+6256+B327+D84A.</summary>
    private static readonly DiscLayout Example = new([new TrackEntry(1, 0), new TrackEntry(2, 11413), new TrackEntry(3, 25024), new TrackEntry(4, 45713)], 55220);

    [Fact]
    public void The_table_of_contents_CTDB_is_asked_by()
    {
        Assert.Equal("0:11413:25024:45713:55220", Ctdb.Toc(Example));
        Assert.Equal("https://db.cue.tools/lookup2.php?version=3&ctdb=1&fuzzy=1&toc=0:11413:25024:45713:55220", Ctdb.LookupUri(Example).ToString());
        var enhanced = new DiscLayout([new TrackEntry(1, 0), new TrackEntry(2, 15000), new TrackEntry(3, 41400, Audio: false)], 60000);
        Assert.Equal("0:15000:-41400:60000", Ctdb.Toc(enhanced));
    }

    [Fact]
    public void AccurateRips_disc_IDs_and_file_address()
    {
        var (n, id1, id2, freedb) = AccurateRip.Ids(Example);
        Assert.Equal(4, n);
        Assert.Equal(0x0002189au, id1);
        Assert.Equal(0x00087f33u, id2);
        Assert.Equal("1f02e004", freedb);
        Assert.Equal("https://www.accuraterip.com/accuraterip/a/9/8/dBAR-004-0002189a-00087f33-1f02e004.bin", AccurateRip.Url(Example));
    }

    [Fact]
    public void AccurateRips_file_is_read_by_pressing_and_track()
    {
        var (n, id1, id2, freedb) = AccurateRip.Ids(Example);
        var file = new List<byte>();
        foreach (var (confidence, crcBase) in new[] { (12, 0x1000u), (3, 0x2000u) })
        {
            var header = new byte[13];
            header[0] = (byte)n;
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(1), id1);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(5), id2);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(9), Convert.ToUInt32(freedb, 16));
            file.AddRange(header);
            for (var t = 0; t < n; t++)
            {
                var entry = new byte[9];
                entry[0] = (byte)confidence;
                BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(1), t == 2 && confidence == 3 ? 0 : crcBase + (uint)t);
                file.AddRange(entry);
            }
        }
        var entries = AccurateRip.Read(file.ToArray(), Example);
        Assert.Equal(7, entries.Count);   // one checksum of 0 left out
        Assert.Contains(new AccurateRipEntry(1, 12, 0x1000, 0), entries);
        Assert.Contains(new AccurateRipEntry(4, 3, 0x2003, 0), entries);
    }

    [Fact]
    public void AccurateRip_checksums_count_each_sample_by_its_place_and_leave_out_the_discs_ends()
    {
        // Every sample 1 (left 1, right 0): a track's v1 is then the sum of the places counted.
        var ones = new OnesAudio();
        const long Length = 10_000;
        static uint Sum(long from, long to) => (uint)((to * (to + 1) - (from - 1) * from) / 2);
        Assert.Equal(Sum(1, Length), AccurateRip.Track(ones, 0, Length, false, false).V1);
        Assert.Equal(Sum(AccurateRip.SkippedFirst + 1, Length), AccurateRip.Track(ones, 0, Length, true, false).V1);
        Assert.Equal(Sum(1, Length - AccurateRip.SkippedLast), AccurateRip.Track(ones, 0, Length, false, true).V1);
        // Small products: v2 adds nothing from the high halves.
        Assert.Equal(AccurateRip.Track(ones, 0, Length, false, false).V1, AccurateRip.Track(ones, 0, Length, false, false).V2);
    }

    private sealed class OnesAudio : IDiscAudio
    {
        public DiscLayout Layout => Example;

        public void Read(long first, Span<byte> into, int shift = 0)
        {
            for (var i = 0; i < into.Length; i += 4) BinaryPrimitives.WriteUInt32LittleEndian(into[i..], 1);
        }
    }

    [Fact]
    public void CTDBs_answer_is_read_entry_by_entry()
    {
        var xml = """
            <ctdb xmlns="http://db.cuetools.net/ns/mmd-1.0#" xmlns:ext="http://db.cuetools.net/ns/ext-1.0#">
             <entry confidence="18" crc32="1a2b3c4d" hasparity="http://p.cuetools.net/1" id="1" npar="16" stride="5880" toc="0:100:200" trackcrcs="0badcafe 12345678" />
             <entry confidence="1" crc32="9abcdef0" id="2" npar="16" stride="5880" toc="0:100:200" trackcrcs="76543210" />
             <metadata />
            </ctdb>
            """;
        var entries = Ctdb.Read(xml, 2);
        var entry = Assert.Single(entries);    // the second has the wrong number of tracks
        Assert.Equal(18, entry.Confidence);
        Assert.Equal(0x1a2b3c4du, entry.Crc);
        Assert.Equal([0x0badcafeu, 0x12345678u], entry.TrackCrcs);
        Assert.True(entry.HasParity);
        Assert.Empty(Ctdb.Read("<ctdb />", 2));
        Assert.Empty(Ctdb.Read("not xml", 2));
    }

    [Fact]
    public void CTDBs_ranges_leave_out_the_first_stride_and_the_last_with_the_remainder()
    {
        var layout = new DiscLayout([new TrackEntry(1, 0), new TrackEntry(2, 1000), new TrackEntry(3, 2001)], 3000);
        var length = 3000L * Cd.SamplesPerSector;
        Assert.Equal(CtdbCheck.Stride + length % CtdbCheck.Stride, CtdbCheck.Tail(layout));
        var windows = CtdbCheck.Windows(layout);
        Assert.Equal((1, (long)CtdbCheck.Stride, 1000L * Cd.SamplesPerSector), windows[0]);
        Assert.Equal((2, 1000L * Cd.SamplesPerSector, 2001L * Cd.SamplesPerSector), windows[1]);
        Assert.Equal((3, 2001L * Cd.SamplesPerSector, length - CtdbCheck.Tail(layout)), windows[2]);
        Assert.Equal(((long)CtdbCheck.Stride, length - CtdbCheck.Tail(layout)), CtdbCheck.DiscWindow(layout));
    }

    /// <summary>CTDB's entry for a made-up disc: the CRCs of its own audio, as if 5 people had read it.</summary>
    internal static CtdbEntry EntryFor(FakeDisc disc, int confidence = 5)
    {
        var truth = CtdbCheck.Check(new TruthAudio(disc), []);
        return new CtdbEntry(1, confidence, truth.DiscCrc, [.. truth.Tracks.Select(t => t.Crc)], false);
    }

    internal static string AnswerFor(FakeDisc disc, int confidence = 5)
    {
        var entry = EntryFor(disc, confidence);
        return $"<ctdb><entry confidence=\"{confidence}\" crc32=\"{entry.Crc:x8}\" id=\"1\" trackcrcs=\"{string.Join(' ', entry.TrackCrcs.Select(c => c.ToString("x8")))}\" /></ctdb>";
    }

    [Fact]
    public void A_read_with_the_right_offset_matches_and_one_without_finds_it()
    {
        var disc = FakeDisc.OfLengths(20, 15, 25);
        var entries = new[] { EntryFor(disc) };
        var drive = new FakeDrive("F:") { ReadOffset = 30 };
        drive.Insert(disc);
        var info = DiscReading.Read(drive)!;

        using (var right = DiscRipper.Read(drive, info, new ReadOptions { ReadOffset = 30 }, cancel: TestContext.Current.CancellationToken))
        {
            var check = CtdbCheck.Check(new RipAudio(right), entries);
            Assert.True(check.Accurate);
            Assert.All(check.Tracks, t => Assert.Equal(5, t.Confidence));
            Assert.Equal(5, check.DiscConfidence);
        }

        drive.Insert(disc);
        using var unknown = DiscRipper.Read(drive, info, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(CtdbCheck.Check(new RipAudio(unknown), entries).Tracks, t => t.Accurate);
        var found = CtdbCheck.Compare(new RipAudio(unknown), entries, TestContext.Current.CancellationToken);
        var pressing = Assert.Single(found.Pressings);
        Assert.Equal(30, pressing.Shift);
        Assert.Equal([0, 1, 2], pressing.Tracks);
        Assert.True(found.Accurate);
        Assert.Equal(5, found.DiscConfidence);
        Assert.All(found.Tracks, t => Assert.Equal((5, 30), (t.Confidence, t.Shift)));
        var other = CtdbCheck.Compare(new RipAudio(unknown), [EntryFor(FakeDisc.Seeded(9, 20, 15, 25))], TestContext.Current.CancellationToken);
        Assert.Empty(other.Pressings);
        Assert.False(other.Accurate);
        Assert.Equal(CtdbCheck.Check(new RipAudio(unknown), []).DiscCrc, other.DiscCrc);
    }

    [Fact]
    public void A_track_one_person_read_differently_still_matches_the_pressing_most_people_have()
    {
        // As a real disc did: at its own place one other person's copy, wrong in track 2; 12 samples on, thirty people's.
        var disc = FakeDisc.OfLengths(20, 15, 25);
        var audio = new TruthAudio(disc);
        var own = CtdbCheck.Check(audio, []);
        var theirs = CtdbCheck.Check(audio, [], shift: 12);
        var one = new CtdbEntry(1, 1, 7, [own.Tracks[0].Crc, 0xBAD, own.Tracks[2].Crc], false);
        var many = new CtdbEntry(2, 30, theirs.DiscCrc, [.. theirs.Tracks.Select(t => t.Crc)], true);
        Assert.False(CtdbCheck.Compare(audio, [one], TestContext.Current.CancellationToken).Accurate);
        var check = CtdbCheck.Compare(audio, [one, many], TestContext.Current.CancellationToken);
        Assert.True(check.Accurate);
        Assert.Equal(30, check.DiscConfidence);
        Assert.Equal([30, 30, 30], check.Tracks.Select(t => t.Confidence));
        Assert.Equal([many, one], check.Pressings.Select(p => p.Entry));
    }

    [Fact]
    public void Tracks_that_match_only_at_places_apart_leave_a_gap_that_nobody_vouches_for()
    {
        var disc = FakeDisc.OfLengths(20, 15);
        var audio = new TruthAudio(disc);
        var first = CtdbCheck.Check(audio, [], shift: -40).Tracks[0].Crc;
        var second = CtdbCheck.Check(audio, [], shift: 40).Tracks[1].Crc;
        var check = CtdbCheck.Compare(audio, [new CtdbEntry(1, 3, 0, [first, 0], false), new CtdbEntry(2, 3, 0, [0, second], false)], TestContext.Current.CancellationToken);
        Assert.All(check.Tracks, t => Assert.True(t.Accurate));
        Assert.False(check.Whole);
        Assert.False(check.Accurate);
    }

    [Theory]
    [InlineData(16, 8, 0)]
    [InlineData(16, 0, 16)]
    [InlineData(16, 3, 10)]
    [InlineData(8, 4, 0)]
    public void A_columns_errors_are_found_up_to_half_its_check_words_and_twice_as_many_where_their_places_are_known(int checks, int unknown, int known)
    {
        const int Rows = 30_000;
        var random = new Random(7);
        for (var round = 0; round < 20; round++)
        {
            var wrong = new Dictionary<int, ushort>();
            while (wrong.Count < unknown + known) wrong[random.Next(Rows)] = (ushort)random.Next(1, 65536);
            var s = Differences(wrong, checks);
            var places = wrong.Keys.Take(known).ToArray();
            var solved = CtdbRepair.Solve(s, Rows, places);
            Assert.NotNull(solved);
            Assert.Equal(wrong.OrderBy(w => w.Key).Select(w => (w.Key, w.Value)), solved.OrderBy(e => e.FromLast));
        }
        // One more than it can say: no answer, rather than a wrong one.
        var tooMany = new Dictionary<int, ushort>();
        while (tooMany.Count < checks / 2 + 1) tooMany[random.Next(Rows)] = (ushort)random.Next(1, 65536);
        Assert.Null(CtdbRepair.Solve(Differences(tooMany, checks), Rows, []));
    }

    /// <summary>What a column's check words differ by with these errors, worked out the long way round.</summary>
    private static ushort[] Differences(Dictionary<int, ushort> wrong, int checks)
    {
        static ushort Double(ushort x) => (ushort)((x << 1) ^ ((x & 0x8000) != 0 ? 0x100B : 0));
        var s = new ushort[checks];
        foreach (var (fromLast, value) in wrong)
        {
            var x = value;
            for (var j = 0; j < checks; j++)
            {
                s[j] ^= x;
                for (var i = 0; i < fromLast; i++) x = Double(x);
            }
        }
        return s;
    }

    [Fact]
    public void A_scratched_read_is_repaired_from_a_pressing_a_few_samples_away()
    {
        var disc = FakeDisc.OfLengths(20, 15, 25);
        var truth = new TruthAudio(disc);
        var drive = new FakeDrive("F:");
        // Twelve sectors in a row, and some more elsewhere.
        for (var s = 2000; s < 2012; s++) drive.AlwaysWrong.Add(s);
        drive.AlwaysWrong.Add(3100);
        drive.Insert(disc);
        using var rip = DiscRipper.Read(drive, DiscReading.Read(drive)!, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        var data = CtdbRepair.DataFor(new Shifted(truth, 12));
        Assert.Equal(16 * 2 * CtdbRepair.Columns, data.Length);
        var plan = CtdbRepair.Find(new RipAudio(rip), data, 12, cancel: TestContext.Current.CancellationToken);
        Assert.Equal(0, plan.LostColumns);
        var mended = new RepairedAudio(new RipAudio(rip), plan.Words);
        Assert.Equal(CtdbCheck.Check(truth, []).Tracks, CtdbCheck.Check(mended, []).Tracks);
        // Audio that's right needs nothing.
        Assert.Empty(CtdbRepair.Find(truth, data, 12, cancel: TestContext.Current.CancellationToken).Words);
    }

    internal sealed class Shifted(IDiscAudio audio, int by) : IDiscAudio
    {
        public DiscLayout Layout => audio.Layout;
        public void Read(long first, Span<byte> into, int shift = 0) => audio.Read(first, into, shift + by);
    }
}

/// <summary>The CTDB client and the verifier, which share CTDB's one-request-at-a-time gate: run one after another.</summary>
[Collection("CTDB")]
public sealed class CtdbClientTests : IDisposable
{
    private readonly string cache = WorkFolder.Make("ctdb");

    public CtdbClientTests()
    {
        CtdbClient.Reset();
        CtdbClient.Apart = TimeSpan.Zero;
    }

    public void Dispose()
    {
        CtdbClient.Reset();
        Directory.Delete(cache, recursive: true);
    }

    private sealed class FakeCtdb(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage Xml(string xml, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(xml, Encoding.UTF8, "text/xml") };

    [Fact]
    public async Task A_disc_CTDB_has_is_asked_about_once()
    {
        var disc = FakeDisc.OfLengths(20, 15);
        var server = new FakeCtdb(request =>
        {
            Assert.Contains("toc=0:1500:2625", request.RequestUri!.Query);
            return Xml(CheckingTests.AnswerFor(disc));
        });
        var client = new CtdbClient(new HttpClient(server), cache);
        var first = await client.LookupAsync(disc.Layout, TestContext.Current.CancellationToken);
        Assert.Equal(CtdbAnswer.Found, first.Answer);
        Assert.False(first.FromCache);
        var again = await client.LookupAsync(disc.Layout, TestContext.Current.CancellationToken);
        Assert.Equal(CtdbAnswer.Found, again.Answer);
        Assert.True(again.FromCache);
        Assert.Equal(1, server.Asked);
    }

    [Fact]
    public async Task A_disc_CTDB_hasnt_is_asked_about_again_only_after_a_day()
    {
        var disc = FakeDisc.OfLengths(20, 15);
        var server = new FakeCtdb(_ => Xml("<ctdb />"));
        var client = new CtdbClient(new HttpClient(server), cache);
        Assert.Equal(CtdbAnswer.NotInDatabase, (await client.LookupAsync(disc.Layout, TestContext.Current.CancellationToken)).Answer);
        Assert.Equal(CtdbAnswer.NotInDatabase, (await client.LookupAsync(disc.Layout, TestContext.Current.CancellationToken)).Answer);
        Assert.Equal(1, server.Asked);
        foreach (var file in Directory.GetFiles(cache, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-2));
        await client.LookupAsync(disc.Layout, TestContext.Current.CancellationToken);
        Assert.Equal(2, server.Asked);
    }

    [Fact]
    public async Task A_refusal_or_no_answer_backs_off_for_an_hour()
    {
        var disc = FakeDisc.OfLengths(20, 15);
        var server = new FakeCtdb(_ => Xml("", HttpStatusCode.ServiceUnavailable));
        var client = new CtdbClient(new HttpClient(server), cache);
        var refused = await client.LookupAsync(disc.Layout, TestContext.Current.CancellationToken);
        Assert.Equal(CtdbAnswer.Unavailable, refused.Answer);
        Assert.Contains("503", refused.Problem);
        var backedOff = await client.LookupAsync(disc.Layout, TestContext.Current.CancellationToken);
        Assert.Equal(CtdbAnswer.Unavailable, backedOff.Answer);
        Assert.Contains("isn't asked again until", backedOff.Problem);
        Assert.Equal(1, server.Asked);

        CtdbClient.Reset();
        var unreachable = new CtdbClient(new HttpClient(new FakeCtdb(_ => throw new HttpRequestException("No such host"))), cache);
        Assert.Contains("couldn't be reached", (await unreachable.LookupAsync(disc.Layout, TestContext.Current.CancellationToken)).Problem);
    }

    [Fact]
    public async Task Requests_wait_their_turn_and_are_spaced_out()
    {
        CtdbClient.Apart = TimeSpan.FromMilliseconds(200);
        var discs = new[] { FakeDisc.OfLengths(20), FakeDisc.OfLengths(21), FakeDisc.OfLengths(22) };
        var times = new List<DateTime>();
        var server = new FakeCtdb(_ =>
        {
            lock (times) times.Add(DateTime.UtcNow);
            return Xml("<ctdb />");
        });
        var client = new CtdbClient(new HttpClient(server), cache);
        await Task.WhenAll(discs.Select(d => client.LookupAsync(d.Layout, TestContext.Current.CancellationToken)));
        times.Sort();
        Assert.Equal(3, times.Count);
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.True(pair.Second - pair.First >= TimeSpan.FromMilliseconds(180)));
    }

    private (FakeDrive Drive, FakeDisc Disc, DiscInfo Info, CtdbClient Client) Verifying(Action<FakeDrive>? setUp = null, int offset = 0)
    {
        var disc = FakeDisc.OfLengths(20, 15, 25);
        var drive = new FakeDrive("F:") { ReadOffset = offset, SupportsC2 = false };
        setUp?.Invoke(drive);
        drive.Insert(disc);
        var client = new CtdbClient(new HttpClient(new FakeCtdb(_ => Xml(CheckingTests.AnswerFor(disc)))), cache);
        return (drive, disc, DiscReading.Read(drive)!, client);
    }

    [Fact]
    public async Task A_good_read_is_accurate_and_the_offset_is_found_the_first_time()
    {
        var (drive, _, info, client) = Verifying(offset: -48);
        using var rip = DiscRipper.Read(drive, info, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        var result = await DiscVerifier.VerifyAsync(drive, rip, client, new ReadOptions(), cancel: TestContext.Current.CancellationToken, learn: true);
        Assert.True(result.Accurate);
        Assert.Equal(-48, result.FoundOffset);
        Assert.Equal(-48, rip.ReadOffset);
        Assert.Empty(result.TracksReadAgain);
    }

    [Fact]
    public async Task A_disc_pressed_twice_a_few_samples_apart_says_both_offsets_when_learning()
    {
        // CTDB has the disc as it is, and a pressing of it whose audio starts 12 samples later: the read matches either way.
        var disc = FakeDisc.OfLengths(20, 15, 25);
        var drive = new FakeDrive("F:") { ReadOffset = 30 };
        drive.Insert(disc);
        var info = DiscReading.Read(drive)!;
        using var rip = DiscRipper.Read(drive, info, new ReadOptions { ReadOffset = 30 }, cancel: TestContext.Current.CancellationToken);
        var other = CtdbCheck.Check(new RipAudio(rip), [], shift: 12);
        var xml = CheckingTests.AnswerFor(disc).Replace("</ctdb>", $"<entry confidence=\"40\" crc32=\"{other.DiscCrc:x8}\" id=\"2\" trackcrcs=\"{string.Join(' ', other.Tracks.Select(t => t.Crc.ToString("x8")))}\" /></ctdb>");
        var client = new CtdbClient(new HttpClient(new FakeCtdb(_ => Xml(xml))), cache);
        var known = await DiscVerifier.VerifyAsync(drive, rip, client, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        Assert.Equal([30, 42], known.Offsets.Order());
        Assert.Null(known.FoundOffset);
        var learning = await DiscVerifier.VerifyAsync(drive, rip, client, new ReadOptions(), cancel: TestContext.Current.CancellationToken, learn: true);
        Assert.Equal([30, 42], learning.Offsets.Order());
        // It matched as read, so it's kept as read.
        Assert.Null(learning.FoundOffset);
        Assert.Equal(30, rip.ReadOffset);
        Assert.True(learning.Accurate);
    }

    [Fact]
    public async Task A_track_read_wrong_with_no_sign_of_it_is_read_again_and_then_matches()
    {
        // A drive without C2 bits reads one sector of track 2 wrong the first time: only the checksum shows it.
        var (drive, _, info, client) = Verifying(d => d.WrongFirst[2000] = 1);
        using var rip = DiscRipper.Read(drive, info, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        Assert.Equal(SectorState.Read, rip.State(2000));
        var result = await DiscVerifier.VerifyAsync(drive, rip, client, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        Assert.Equal([2], result.TracksReadAgain);
        Assert.True(result.Accurate);
        // Fixed by reading it again, and then vouched for by the checksum.
        Assert.Equal(SectorState.Confirmed, rip.State(2000));
    }

    [Fact]
    public async Task A_sector_always_read_wrong_leaves_its_track_not_accurate()
    {
        var (drive, _, info, client) = Verifying(d => d.AlwaysWrong.Add(3000));
        using var rip = DiscRipper.Read(drive, info, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        var result = await DiscVerifier.VerifyAsync(drive, rip, client, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        Assert.False(result.Accurate);
        Assert.Equal([3], result.TracksReadAgain);
        Assert.Equal([true, true, false], result.Check!.Tracks.Select(t => t.Accurate));
    }

    [Fact]
    public async Task A_disc_of_another_pressing_is_kept_at_the_drives_own_offset_when_thats_known()
    {
        var (drive, disc, info, _) = Verifying(offset: 6);
        var other = CtdbCheck.Check(new TruthAudio(disc), [], shift: 681);
        var xml = $"<ctdb><entry confidence=\"30\" crc32=\"{other.DiscCrc:x8}\" id=\"2\" trackcrcs=\"{string.Join(' ', other.Tracks.Select(t => t.Crc.ToString("x8")))}\" /></ctdb>";
        var client = new CtdbClient(new HttpClient(new FakeCtdb(_ => Xml(xml))), cache);
        using var rip = DiscRipper.Read(drive, info, new ReadOptions { ReadOffset = 6 }, cancel: TestContext.Current.CancellationToken);
        var result = await DiscVerifier.VerifyAsync(drive, rip, client, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        Assert.True(result.Accurate);
        Assert.Null(result.FoundOffset);
        Assert.Equal(6, rip.ReadOffset);
        Assert.All(result.Check!.Tracks, t => Assert.Equal(681, t.Shift));
        Assert.Equal(1, drive.ReadsOf(1000));
    }

    [Fact]
    public async Task A_track_that_matches_is_right_whatever_the_drive_said_and_isnt_read_again()
    {
        // The drive says there are C2 errors in sectors it gives right: the checksum knows better.
        var (drive, _, info, client) = Verifying();
        var honest = new FakeDrive("G:");
        honest.AlwaysWithErrors.UnionWith([2000, 2001]);
        honest.Insert(drive.Disc);
        using var rip = DiscRipper.Read(honest, info, new ReadOptions { CheckFirst = true }, cancel: TestContext.Current.CancellationToken);
        Assert.Equal(SectorState.Suspect, rip.State(2000));
        var result = await DiscVerifier.VerifyAsync(honest, rip, client, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        Assert.True(result.Accurate);
        Assert.Equal(SectorState.Confirmed, rip.State(2000));
        Assert.Equal(1, honest.ReadsOf(2000));
        Assert.Empty(rip.Unverified);
    }

    [Fact]
    public async Task A_sector_the_disc_never_gives_right_is_repaired_from_CTDBs_data_without_the_drive()
    {
        var disc = FakeDisc.OfLengths(20, 15, 25);
        var drive = new FakeDrive("F:") { SupportsC2 = false };
        drive.AlwaysWrong.Add(3000);
        drive.Insert(disc);
        var data = CtdbRepair.DataFor(new TruthAudio(disc));
        var server = new FakeCtdb(request => request.RequestUri == Ctdb.RepairUri(1)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) }
            : Xml(CheckingTests.AnswerFor(disc).Replace(" id=", " hasparity=\"http://p.cuetools.net/1\" id=")));
        var client = new CtdbClient(new HttpClient(server), cache);
        using var rip = DiscRipper.Read(drive, DiscReading.Read(drive)!, new ReadOptions { CheckFirst = true }, cancel: TestContext.Current.CancellationToken);
        var result = await DiscVerifier.VerifyAsync(drive, rip, client, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        Assert.True(result.Accurate);
        Assert.Equal(3, Assert.Single(result.Repaired).Key);
        Assert.InRange(result.Repaired[3], 1, 20);
        Assert.Empty(result.TracksReadAgain);
        Assert.Equal(1, drive.ReadsOf(3000));
        Assert.Equal(CtdbCheck.Check(new TruthAudio(disc), []).Tracks, CtdbCheck.Check(new RipAudio(rip), []).Tracks);
        // Asked for once: the second time it's in the cache.
        Assert.NotNull(await client.RepairDataAsync(result.Lookup.Entries[0], TestContext.Current.CancellationToken));
        Assert.Equal(2, server.Asked);
    }

    [Fact]
    public async Task One_persons_read_isnt_enough_to_repair_by()
    {
        var disc = FakeDisc.OfLengths(20, 15, 25);
        var drive = new FakeDrive("F:") { SupportsC2 = false };
        drive.AlwaysWrong.Add(3000);
        drive.Insert(disc);
        var server = new FakeCtdb(request =>
        {
            Assert.NotEqual("p.cuetools.net", request.RequestUri!.Host);
            return Xml(CheckingTests.AnswerFor(disc, 1).Replace(" id=", " hasparity=\"http://p.cuetools.net/1\" id="));
        });
        using var rip = DiscRipper.Read(drive, DiscReading.Read(drive)!, new ReadOptions { CheckFirst = true }, cancel: TestContext.Current.CancellationToken);
        var result = await DiscVerifier.VerifyAsync(drive, rip, new CtdbClient(new HttpClient(server), cache), new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        Assert.False(result.Accurate);
        Assert.Empty(result.Repaired);
    }

    [Fact]
    public async Task A_disc_none_of_whose_tracks_CTDB_has_is_left_for_a_secure_read_too()
    {
        var (drive, _, info, _) = Verifying();
        var other = FakeDisc.Seeded(9, 20, 15, 25);
        var client = new CtdbClient(new HttpClient(new FakeCtdb(_ => Xml(CheckingTests.AnswerFor(other)))), cache);
        using var rip = DiscRipper.Read(drive, info, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        var result = await DiscVerifier.VerifyAsync(drive, rip, client, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        Assert.True(result.AnotherPressing);
        Assert.True(result.NeedsSecureRead);
        Assert.Empty(result.TracksReadAgain);
    }

    [Fact]
    public async Task A_disc_CTDB_doesnt_have_is_left_for_a_secure_read()
    {
        var disc = FakeDisc.OfLengths(20, 15);
        var drive = new FakeDrive("F:");
        drive.Insert(disc);
        using var rip = DiscRipper.Read(drive, DiscReading.Read(drive)!, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        var client = new CtdbClient(new HttpClient(new FakeCtdb(_ => Xml("<ctdb />"))), cache);
        var result = await DiscVerifier.VerifyAsync(drive, rip, client, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        Assert.True(result.NeedsSecureRead);
        Assert.Null(result.Check);
    }
}
