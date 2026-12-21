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
        store = new SettingsStore(new Settings { MusicFolder = Path.Combine(folder, "Music"), DiscTimeLimitMinutes = 1 }, null);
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
        // The drive's offset, found from CTDB, is kept for its next disc.
        Assert.Equal(30, store.ReadOffset(drive));
        // The work file is gone.
        Assert.False(Directory.Exists(Path.Combine(store.Settings.MusicFolder, ".cd-keeper")));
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
}
