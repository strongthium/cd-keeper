using System.Net;
using System.Text;
using Strongthium.CdKeeper.Checking;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Flac;
using Strongthium.CdKeeper.Line;

namespace Strongthium.CdKeeper.Tests;

/// <summary>The whole line, on made-up drives, with made-up answers from music-id, CTDB and the Cover Art Archive.</summary>
[Collection("CTDB")]
public sealed class KeeperTests : IDisposable
{
    private readonly string folder = WorkFolder.Make("keeper");
    private readonly Dictionary<string, string> releases = [];       // disc ID to a /v1/disc answer
    private readonly Dictionary<string, string> ctdbAnswers = [];    // toc to CTDB's answer
    private readonly List<string> asked = [];
    private readonly SettingsStore store;
    private readonly Library library;
    private readonly Keeper keeper;
    private readonly FakeDrive first = new("F:", "Strongthium Test Drive", "0001") { SupportsC2 = false };
    private readonly FakeDrive second = new("G:", "Strongthium Test Drive", "0002") { SupportsC2 = false };

    public KeeperTests()
    {
        CtdbClient.Reset();
        CtdbClient.Apart = TimeSpan.Zero;
        store = new SettingsStore(new Settings { MusicFolder = Path.Combine(folder, "Music"), DiscTimeLimitMinutes = 1 }, null, new OffsetList(DriveOffsetTests.List));
        library = new Library(Path.Combine(folder, "library.json"));
        var http = new HttpClient(new FakeWeb(Answer));
        keeper = new Keeper(store, library, http, Path.Combine(folder, "cache"), [first, second]);
        keeper.Start();
    }

    public void Dispose()
    {
        keeper.Dispose();
        CtdbClient.Reset();
        Directory.Delete(folder, recursive: true);
    }

    private sealed class FakeWeb(Func<HttpRequestMessage, string?, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            answer(request, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
    }

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xC0, 0, 17, 8, 0x01, 0xF4, 0x01, 0xF4, 3, .. new byte[9], 0xFF, 0xD9];

    private HttpResponseMessage Answer(HttpRequestMessage request, string? body)
    {
        var url = request.RequestUri!.ToString();
        lock (asked) asked.Add(url);
        if (url.StartsWith("http://127.0.0.1:7845/v1/disc", StringComparison.Ordinal))
        {
            var discId = releases.Keys.FirstOrDefault(id => body!.Contains(TocOf(id)));
            var json = discId is null ? """{"discid":"","results":[],"licenses":{"musicbrainz":"CC0-1.0"}}""" : releases[discId];
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
        if (url.StartsWith(Ctdb.LookupAddress, StringComparison.Ordinal))
        {
            var toc = url[(url.IndexOf("toc=", StringComparison.Ordinal) + 4)..];
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ctdbAnswers.GetValueOrDefault(toc, "<ctdb />"), Encoding.UTF8, "text/xml") };
        }
        if (url.StartsWith("https://coverartarchive.org/", StringComparison.Ordinal))
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Jpeg) };
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private readonly Dictionary<string, string> tocs = [];
    private string TocOf(string discId) => tocs[discId];

    /// <summary>A made-up disc, which music-id knows (as disc <paramref name="disc"/> of a release of
    /// <paramref name="discs"/>) unless told otherwise, and CTDB has unless told otherwise.</summary>
    private FakeDisc Disc(uint seed, string title, bool known = true, bool inCtdb = true, int disc = 1, int discs = 1, string release = "22222222-0000-4000-8000-000000000100")
    {
        // Lengths of its own, so each disc has its own disc ID.
        var made = FakeDisc.Seeded(seed, 6 + seed * 0.4, 5);
        var layout = made.Layout;
        var discId = DiscIds.MusicBrainz(layout);
        tocs[discId] = "[" + string.Join(",", DiscIds.MusicBrainzToc(layout)) + "]";
        if (known) releases[discId] = Release(title, release, disc, discs);
        if (inCtdb) ctdbAnswers[Ctdb.Toc(layout)] = CheckingTests.AnswerFor(made, 9);
        return made;
    }

    private static string Release(string title, string mbid, int disc, int discs)
    {
        string Medium(int position) => $$"""
            { "position": {{position}}, "count": {{discs}}, "format": "CD", "tracks": 2, "track_list": [
              { "position": 1, "number": "1", "title": "{{title}} One", "mbid": "77777777-0000-4000-8000-00000000{{position}}001",
                "artists": [ { "name": "Ada Band", "join": "" } ], "recording": { "mbid": "11111111-0000-4000-8000-00000000{{position}}001", "title": "{{title}} One" } },
              { "position": 2, "number": "2", "title": "{{title}} Two", "mbid": "77777777-0000-4000-8000-00000000{{position}}002",
                "artists": [ { "name": "Ada Band", "join": "" } ], "recording": { "mbid": "11111111-0000-4000-8000-00000000{{position}}002", "title": "{{title}} Two" } } ] }
            """;
        return $$"""
            { "discid": "", "results": [ { "score": 1, "by": "discid", "release": {
              "mbid": "{{mbid}}", "title": "{{title}}", "artists": [ { "name": "Ada Band", "join": "" } ], "date": "1997",
              "medium": { "position": {{disc}}, "count": {{discs}}, "format": "CD", "tracks": 2 },
              "cover": { "front": true, "url": "https://coverartarchive.org/release/{{mbid}}/front", "thumbnails": { "1200": "https://coverartarchive.org/release/{{mbid}}/front-1200" } },
              "media": [ {{string.Join(",", Enumerable.Range(1, discs).Select(Medium))}} ] } } ], "licenses": { "musicbrainz": "CC0-1.0" } }
            """;
    }

    [Fact]
    public async Task A_disc_put_in_is_read_checked_ejected_and_kept()
    {
        var disc = Disc(1, "First Album");
        var drive = new FakeDrive("H:", "Strongthium Test Drive", "0003") { ReadOffset = 30 };
        using var own = new Keeper(store, library, new HttpClient(new FakeWeb(Answer)), Path.Combine(folder, "cache"), [drive]);
        own.Start();
        drive.Insert(disc);
        await own.IdleAsync();

        Assert.True(drive.Ejected);
        var job = Assert.Single(own.Jobs);
        Assert.Equal(Stage.Done, job.Stage);
        Assert.Equal("First Album", job.Title);
        var record = Assert.Single(library.All);
        Assert.Equal(DiscStanding.Kept, record.Standing);
        Assert.True(record.Accurate);
        Assert.StartsWith("Every track matches CTDB (9).", record.Result);
        Assert.Equal(Path.Combine(store.Settings.MusicFolder, "Ada Band", "First Album (1997)"), record.Folder);
        Assert.Equal(["01 First Album One.flac", "02 First Album Two.flac"], record.Files.Select(Path.GetFileName));
        Assert.True(File.Exists(Path.Combine(record.Folder, "cover.jpg")));
        // The offset it matched CTDB at is what the next disc is read with, though one disc doesn't settle it.
        Assert.Equal(new DriveOffset(OffsetSource.NotKnown, null, 30, 1), store.Offset(drive));
        Assert.Contains("+30 samples, found from CTDB on this disc; the drive's own: not known yet (1 of 3 discs agree)", File.ReadAllText(Directory.GetFiles(record.Folder, "*.log").Single()));
        // The work file is gone.
        Assert.False(Directory.Exists(Path.Combine(store.Settings.MusicFolder, ".cd-keeper")));
    }

    [Fact]
    public async Task Three_discs_settle_the_offset_of_a_drive_whose_model_has_none_of_its_own()
    {
        var drive = new FakeDrive("H:", "Strongthium Varied Drive", "0009") { ReadOffset = 700 };
        using var own = new Keeper(store, library, new HttpClient(new FakeWeb(Answer)), Path.Combine(folder, "cache"), [drive]);
        Assert.Equal(OffsetSource.Purged, store.Offset(drive).Source);
        own.Start();
        // One CTDB doesn't have says nothing, and its record says its offset isn't known.
        drive.Insert(Disc(30, "Rare Album", inCtdb: false));
        await own.IdleAsync();
        Assert.Contains("read offset isn't known yet", Assert.Single(library.All).Result);
        for (uint i = 1; i <= 3; i++)
        {
            Assert.Equal(new DriveOffset(OffsetSource.Purged, null, i == 1 ? 0 : 700, (int)i - 1), store.Offset(drive));
            drive.Insert(Disc(30 + i, $"Key Disc {i}"));
            await own.IdleAsync();
        }
        Assert.Equal(new DriveOffset(OffsetSource.Learned, 700, 700, 0), store.Offset(drive));
        Assert.Equal(3, library.All.Count(r => r.Accurate && r.Result.StartsWith("Every track matches CTDB")));
    }

    [Fact]
    public async Task A_drive_on_the_list_is_read_with_its_offset_from_the_first_disc()
    {
        var drive = new FakeDrive("H:", "Strongthium Listed Drive", "0010") { ReadOffset = 6 };
        using var own = new Keeper(store, library, new HttpClient(new FakeWeb(Answer)), Path.Combine(folder, "cache"), [drive]);
        own.Start();
        drive.Insert(Disc(40, "Listed Album"));
        await own.IdleAsync();
        Assert.Contains("+6 samples, from the list of drives", File.ReadAllText(Directory.GetFiles(Assert.Single(library.All).Folder, "*.log").Single()));
        // Nothing learned, so nothing kept for the drive.
        Assert.Empty(store.Settings.Drives);
    }

    [Fact]
    public async Task A_disc_already_in_when_CD_Keeper_starts_is_backed_up_and_an_empty_drive_says_nothing()
    {
        var disc = Disc(16, "Waiting Album");
        var full = new FakeDrive("H:", "Strongthium Test Drive", "0004");
        var empty = new FakeDrive("I:", "Strongthium Test Drive", "0005");
        full.Insert(disc);
        using var own = new Keeper(store, library, new HttpClient(new FakeWeb(Answer)), Path.Combine(folder, "cache"), [full, empty]);
        own.Start();
        await own.IdleAsync();
        Assert.Equal("Waiting Album", Assert.Single(library.All).Title);
        Assert.True(full.Ejected);
        Assert.Equal(full, Assert.Single(own.Jobs).Drive);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_disc_put_in_while_an_empty_drive_is_being_looked_at_is_backed_up(int look)
    {
        var disc = Disc(21, "Hasty Album");
        var drive = new FakeDrive("H:", "Strongthium Test Drive", "0007");
        var looks = 0;
        // The drive has answered "no disc" by the time it's put in: at the first look, or at the one that makes sure.
        drive.Looked = () => { if (++looks == look) drive.Insert(disc); };
        using var own = new Keeper(store, library, new HttpClient(new FakeWeb(Answer)), Path.Combine(folder, "cache"), [drive]);
        own.Start();
        await own.IdleAsync();
        Assert.Equal("Hasty Album", Assert.Single(library.All).Title);
        Assert.True(drive.Ejected);
        Assert.Equal(Stage.Done, Assert.Single(own.Jobs).Stage);
    }

    [Fact]
    public async Task A_drive_that_says_the_disc_changed_while_its_read_doesnt_have_it_read_twice()
    {
        store.Update(s => s.EjectWhenDone = false);
        var disc = Disc(22, "Steady Album");
        var drive = new FakeDrive("H:", "Strongthium Test Drive", "0008");
        using var own = new Keeper(store, library, new HttpClient(new FakeWeb(Answer)), Path.Combine(folder, "cache"), [drive]);
        own.Start();
        await own.IdleAsync();
        // The same disc said to be new, once, while it's being looked at.
        var looks = 0;
        drive.Looked = () => { if (++looks == 1) drive.Insert(disc); };
        drive.Insert(disc);
        await own.IdleAsync();
        Assert.Equal("Steady Album", Assert.Single(library.All).Title);
        Assert.Single(own.Jobs);
        Assert.InRange(drive.SectorsRead, disc.Layout.LeadOut, disc.Layout.LeadOut * 3L / 2);
    }

    [Fact]
    public async Task Without_start_on_insert_a_disc_already_in_waits_until_its_drive_is_switched_on_with_it_on()
    {
        store.Update(s => s.StartOnInsert = false);
        var disc = Disc(17, "Patient Album");
        var drive = new FakeDrive("H:", "Strongthium Test Drive", "0006");
        drive.Insert(disc);
        using var own = new Keeper(store, library, new HttpClient(new FakeWeb(Answer)), Path.Combine(folder, "cache"), [drive]);
        own.Start();
        await own.IdleAsync();
        Assert.Empty(own.Jobs);
        Assert.False(drive.Ejected);

        // Switched off and on again, now that discs start as they're put in: the disc in it starts.
        store.Update(s => { s.StartOnInsert = true; s.Use(drive, false); });
        own.Watch(drive);
        store.Update(s => s.Use(drive, true));
        own.Watch(drive);
        await own.IdleAsync();
        Assert.Equal("Patient Album", Assert.Single(library.All).Title);
    }

    [Fact]
    public async Task Two_drives_back_up_their_own_discs_at_the_same_time()
    {
        var a = Disc(2, "Album A");
        var b = Disc(3, "Album B", release: "22222222-0000-4000-8000-000000000200");
        first.SectorTime = second.SectorTime = TimeSpan.FromMilliseconds(1);
        first.Insert(a);
        second.Insert(b);
        await keeper.IdleAsync();
        Assert.Equal(["Album A", "Album B"], library.All.Select(r => r.Title).Order());
        Assert.All(library.All, r => Assert.Equal(DiscStanding.Kept, r.Standing));
        Assert.True(first.Ejected && second.Ejected);
    }

    [Fact]
    public async Task A_disc_music_id_doesnt_know_waits_to_be_tagged_and_is_tagged_once_it_knows()
    {
        var disc = Disc(4, "Later Album", known: false);
        first.Insert(disc);
        await keeper.IdleAsync();
        var record = Assert.Single(library.All);
        Assert.Equal(DiscStanding.NeedsTags, record.Standing);
        Assert.StartsWith("Unknown album", record.Title);

        // music-id knows it now: tagging again finds it, without the disc.
        releases[DiscIds.MusicBrainz(disc.Layout)] = Release("Later Album", "22222222-0000-4000-8000-000000000300", 1, 1);
        Assert.Equal(1, await keeper.RecheckAsync());
        record = Assert.Single(library.All);
        Assert.Equal(DiscStanding.Kept, record.Standing);
        Assert.Equal("Later Album", record.Title);
        Assert.All(record.Files, f => Assert.True(File.Exists(f)));
        var tags = MetadataBlock.ReadVorbisComment(FlacDecoder.Open(record.Files[0]).Metadata.Single(b => b.Type == MetadataBlock.VorbisCommentType).Data, out _);
        Assert.Contains(("ALBUM", "Later Album"), tags);
        Assert.False(Directory.Exists(Path.Combine(store.Settings.MusicFolder, "Unknown artist")));
    }

    [Fact]
    public async Task A_disc_CTDB_doesnt_have_is_read_twice_instead()
    {
        var disc = Disc(5, "Rare Album", inCtdb: false);
        first.Insert(disc);
        await keeper.IdleAsync();
        var record = Assert.Single(library.All);
        Assert.Equal(DiscStanding.Kept, record.Standing);
        Assert.StartsWith("Read twice, the same.", record.Result);
        Assert.True(first.SectorsRead >= 2L * disc.Layout.LeadOut, $"{first.SectorsRead} sectors read");
    }

    [Fact]
    public async Task The_same_disc_again_is_known_and_ejected_without_being_read()
    {
        var disc = Disc(6, "Once Album");
        first.Insert(disc);
        await keeper.IdleAsync();
        var readBefore = first.SectorsRead;
        first.Insert(disc);
        await keeper.IdleAsync();
        Assert.Single(library.All);
        Assert.Equal(Stage.AlreadyKept, keeper.Jobs.First(j => j.Stage != Stage.Done).Stage);
        Assert.True(first.Ejected);
        Assert.Equal(readBefore, first.SectorsRead);
    }

    [Fact]
    public async Task A_kept_disc_whose_folder_was_deleted_is_read_and_kept_again()
    {
        var disc = Disc(18, "Lost Album");
        first.Insert(disc);
        await keeper.IdleAsync();
        Directory.Delete(Assert.Single(library.All).Folder, recursive: true);
        var readBefore = first.SectorsRead;
        first.Insert(disc);
        await keeper.IdleAsync();
        Assert.True(first.SectorsRead > readBefore);
        var record = Assert.Single(library.All);
        Assert.All(record.Files, f => Assert.True(File.Exists(f), f));
    }

    [Fact]
    public async Task A_drive_switched_off_is_left_alone()
    {
        store.Update(s => s.Use(second, false));
        keeper.Watch(second);
        second.Insert(Disc(7, "Ignored Album"));
        await keeper.IdleAsync();
        Assert.Empty(keeper.Jobs);
        Assert.Empty(library.All);
        Assert.False(second.Ejected);
    }

    [Fact]
    public async Task A_track_that_wont_match_CTDB_is_kept_and_listed_to_be_read_again()
    {
        var disc = Disc(8, "Scratched Album");
        first.AlwaysWrong.Add(600);
        first.Insert(disc);
        await keeper.IdleAsync();
        var record = Assert.Single(library.All);
        Assert.Equal(DiscStanding.ReadAgain, record.Standing);
        Assert.Contains("1 tracks don't match CTDB", record.Result);
        Assert.Equal(2, record.Files.Count);
    }

    [Fact]
    public async Task A_disc_read_again_takes_the_place_of_its_earlier_read()
    {
        var disc = Disc(19, "Mended Album");
        first.AlwaysWrong.Add(600);
        first.Insert(disc);
        await keeper.IdleAsync();
        var bad = Assert.Single(library.All);
        Assert.Equal(DiscStanding.ReadAgain, bad.Standing);

        // Cleaned: it reads right now.
        first.AlwaysWrong.Clear();
        first.Insert(disc);
        await keeper.IdleAsync();
        var good = Assert.Single(library.All);
        Assert.Equal(DiscStanding.Kept, good.Standing);
        Assert.Equal(bad.Folder, good.Folder);
        Assert.Equal(bad.Files, good.Files);
        Assert.False(Directory.Exists(bad.Folder + " (copy 2)"));
        Assert.Single(Directory.GetFiles(good.Folder, "*.cue"));
        Assert.Single(Directory.GetFiles(good.Folder, "*.log"));
    }

    [Fact]
    public async Task A_disc_waiting_for_tags_put_in_again_is_only_ejected()
    {
        var disc = Disc(20, "Quiet Album", known: false);
        first.Insert(disc);
        await keeper.IdleAsync();
        Assert.Equal(DiscStanding.NeedsTags, Assert.Single(library.All).Standing);
        var readBefore = first.SectorsRead;
        first.Insert(disc);
        await keeper.IdleAsync();
        Assert.Equal(readBefore, first.SectorsRead);
        Assert.Equal(Stage.AlreadyKept, keeper.Jobs[0].Stage);
    }

    [Fact]
    public async Task Both_discs_of_an_album_go_in_its_one_folder()
    {
        var one = Disc(9, "Double Album", disc: 1, discs: 2, release: "22222222-0000-4000-8000-000000000400");
        var two = Disc(10, "Double Album", disc: 2, discs: 2, release: "22222222-0000-4000-8000-000000000400");
        first.Insert(one);
        await keeper.IdleAsync();
        second.Insert(two);
        await keeper.IdleAsync();
        var folders = library.All.Select(r => r.Folder).Distinct().ToList();
        var albumFolder = Assert.Single(folders);
        Assert.Equal(["1-01 Double Album One.flac", "1-02 Double Album Two.flac", "2-01 Double Album One.flac", "2-02 Double Album Two.flac"],
            Directory.GetFiles(albumFolder, "*.flac").Select(Path.GetFileName).Order());
        Assert.Equal([1, 2], library.DiscsOf("22222222-0000-4000-8000-000000000400"));
        Assert.Equal(2, Directory.GetFiles(albumFolder, "*.cue").Length);
    }

    [Fact]
    public async Task A_second_disc_tagged_later_joins_its_album_folder_and_leaves_the_first_discs_files_alone()
    {
        const string Mbid = "22222222-0000-4000-8000-000000000700";
        var one = Disc(11, "Pair Album", disc: 1, discs: 2, release: Mbid);
        var two = Disc(12, "Pair Album", known: false);
        first.Insert(one);
        await keeper.IdleAsync();
        second.Insert(two);
        await keeper.IdleAsync();
        var albumFolder = library.All.Single(r => r.Standing == DiscStanding.Kept).Folder;
        var firstFiles = Directory.GetFiles(albumFolder).Order().ToList();

        releases[DiscIds.MusicBrainz(two.Layout)] = Release("Pair Album", Mbid, 2, 2);
        Assert.Equal(1, await keeper.RecheckAsync());
        var later = library.All.Single(r => r.DiscNumber == 2);
        Assert.Equal(albumFolder, later.Folder);
        Assert.Equal(["2-01 Pair Album One.flac", "2-02 Pair Album Two.flac"], later.Files.Select(Path.GetFileName));
        Assert.All(firstFiles, f => Assert.True(File.Exists(f), f));
        Assert.Equal(2, Directory.GetFiles(albumFolder, "*.cue").Length);
        Assert.Equal(2, Directory.GetFiles(albumFolder, "*.log").Length);
        Assert.False(Directory.Exists(Path.Combine(store.Settings.MusicFolder, "Unknown artist")));
    }

    [Fact]
    public async Task A_disc_tagged_by_hand_keeps_its_tags_and_music_id_isnt_asked_about_it_again()
    {
        var disc = Disc(13, "Hand Album", known: false);
        first.Insert(disc);
        await keeper.IdleAsync();
        var record = Assert.Single(library.All);
        var album = Tagging.ReleaseTags.Typed(record.Disc, "Hand Album", "Bea Singer", "2001", [("Opening", null), ("Closing", null)]);
        var tagged = await keeper.RetagAsync(record, album, TestContext.Current.CancellationToken);

        Assert.Equal(DiscStanding.Kept, tagged.Standing);
        Assert.True(tagged.ByHand);
        Assert.EndsWith("Tagged by hand.", tagged.Result);
        Assert.Equal(Path.Combine(store.Settings.MusicFolder, "Bea Singer", "Hand Album (2001)"), tagged.Folder);
        Assert.Equal(["01 Opening.flac", "02 Closing.flac"], tagged.Files.Select(Path.GetFileName));
        Assert.Same(tagged, Assert.Single(library.All));

        // music-id comes to know it as something else: what was typed stays.
        releases[DiscIds.MusicBrainz(disc.Layout)] = Release("Other Album", "22222222-0000-4000-8000-000000000800", 1, 1);
        Assert.Equal(0, await keeper.RecheckAsync());
        Assert.Equal("Hand Album", Assert.Single(library.All).Title);
    }

    [Fact]
    public async Task A_disc_moved_out_of_its_albums_folder_leaves_the_other_disc_its_files_cue_and_cover()
    {
        const string Mbid = "22222222-0000-4000-8000-000000000900";
        first.Insert(Disc(14, "Split Album", disc: 1, discs: 2, release: Mbid));
        await keeper.IdleAsync();
        second.Insert(Disc(15, "Split Album", disc: 2, discs: 2, release: Mbid));
        await keeper.IdleAsync();
        var discOne = library.All.Single(r => r.DiscNumber == 1);
        var discTwo = library.All.Single(r => r.DiscNumber == 2);

        var album = Tagging.ReleaseTags.Typed(discOne.Disc, "Another Album", "Ada Band", "1999", []);
        var moved = await keeper.RetagAsync(discOne, album, TestContext.Current.CancellationToken);

        Assert.NotEqual(discTwo.Folder, moved.Folder);
        Assert.All(discTwo.Files, f => Assert.True(File.Exists(f), f));
        Assert.Single(Directory.GetFiles(discTwo.Folder, "*.cue"));
        Assert.Contains("2-01 Split Album One.flac", File.ReadAllText(Directory.GetFiles(discTwo.Folder, "*.cue").Single()));
        Assert.True(File.Exists(Path.Combine(discTwo.Folder, "cover.jpg")));
        Assert.Equal(["01 Track 1.flac", "02 Track 2.flac"], moved.Files.Select(Path.GetFileName));
        // The album typed has no cover of its own: it takes the one the disc had.
        Assert.True(File.Exists(Path.Combine(moved.Folder, "cover.jpg")));
    }
}
