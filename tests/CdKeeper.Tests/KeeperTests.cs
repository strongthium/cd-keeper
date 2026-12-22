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
        if (url.StartsWith("http://127.0.0.1:7845/v1/release/", StringComparison.Ordinal))
        {
            var mbid = url[(url.LastIndexOf('/') + 1)..];
            var release = releases.Values.SelectMany(a => System.Text.Json.JsonDocument.Parse(a).RootElement.GetProperty("results").EnumerateArray())
                .Select(r => r.GetProperty("release")).FirstOrDefault(r => r.GetProperty("mbid").GetString() == mbid);
            return release.ValueKind == System.Text.Json.JsonValueKind.Undefined ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{ "release": {{release.GetRawText()}} }""", Encoding.UTF8, "application/json") };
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
        Assert.Contains("1 track doesn't match CTDB", record.Result);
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
    public async Task Each_disc_of_an_album_goes_in_a_folder_of_its_own_in_the_albums()
    {
        var one = Disc(9, "Double Album", disc: 1, discs: 2, release: "22222222-0000-4000-8000-000000000400");
        var two = Disc(10, "Double Album", disc: 2, discs: 2, release: "22222222-0000-4000-8000-000000000400");
        first.Insert(one);
        await keeper.IdleAsync();
        second.Insert(two);
        await keeper.IdleAsync();
        var album = Path.Combine(store.Settings.MusicFolder, "Ada Band", "Double Album (1997)");
        Assert.Equal([Path.Combine(album, "Disk 1"), Path.Combine(album, "Disk 2")], library.All.OrderBy(r => r.DiscNumber).Select(r => r.Folder));
        Assert.Empty(Directory.GetFiles(album));
        foreach (var record in library.All)
        {
            Assert.Equal(["01 Double Album One.flac", "02 Double Album Two.flac"], Directory.GetFiles(record.Folder, "*.flac").Select(Path.GetFileName).Order());
            Assert.Single(Directory.GetFiles(record.Folder, "*.cue"));
            Assert.True(File.Exists(Path.Combine(record.Folder, "cover.jpg")));
        }
        Assert.Equal([1, 2], library.DiscsOf("22222222-0000-4000-8000-000000000400"));
        Assert.Equal([1, 2], library.SetOf(library.All[0]).Select(r => r.DiscNumber));
    }

    /// <summary>A set of two discs kept as an earlier CD Keeper did: together in the album's folder.</summary>
    private async Task<string> TogetherAsync(uint seed, string title, string mbid)
    {
        store.Update(s => s.DiscFolderPattern = "");
        first.Insert(Disc(seed, title, disc: 1, discs: 2, release: mbid));
        await keeper.IdleAsync();
        second.Insert(Disc(seed + 1, title, disc: 2, discs: 2, release: mbid));
        await keeper.IdleAsync();
        store.Update(s => s.DiscFolderPattern = "Disk {disc}");
        var folder = Assert.Single(library.All.Select(r => r.Folder).Distinct());
        Assert.Equal(["1-01", "1-02", "2-01", "2-02"], Directory.GetFiles(folder, "*.flac").Select(f => Path.GetFileName(f)[..4]).Order());
        return folder;
    }

    [Fact]
    public async Task A_set_kept_together_is_put_in_folders_of_its_discs_with_nothing_in_the_songs_changed()
    {
        var album = await TogetherAsync(70, "Old Set", "22222222-0000-4000-8000-000000001100");
        var before = library.All.OrderBy(r => r.DiscNumber).SelectMany(r => r.Files).Select(File.ReadAllBytes).ToList();
        Assert.Equal(2, await keeper.ArrangeAsync());

        var after = library.All.OrderBy(r => r.DiscNumber).ToList();
        Assert.Equal([Path.Combine(album, "Disk 1"), Path.Combine(album, "Disk 2")], after.Select(r => r.Folder));
        Assert.Equal(["01 Old Set One.flac", "02 Old Set Two.flac"], after[1].Files.Select(Path.GetFileName));
        Assert.Equal(before, after.SelectMany(r => r.Files).Select(File.ReadAllBytes));
        foreach (var record in after)
        {
            Assert.Contains("FILE \"01 Old Set One.flac\" WAVE", File.ReadAllText(Directory.GetFiles(record.Folder, "*.cue").Single()));
            Assert.Single(Directory.GetFiles(record.Folder, "*.log"));
            Assert.True(File.Exists(Path.Combine(record.Folder, "cover.jpg")));
        }
        Assert.Empty(Directory.GetFiles(album));
        Assert.Equal(0, await keeper.ArrangeAsync());
    }

    [Fact]
    public async Task A_song_in_use_leaves_its_disc_whole_where_it_was_until_next_time()
    {
        var album = await TogetherAsync(72, "Played Set", "22222222-0000-4000-8000-000000001200");
        var one = library.All.Single(r => r.DiscNumber == 1);
        using (File.Open(one.Files[1], FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(1, await keeper.ArrangeAsync());
        Assert.Same(one, library.All.Single(r => r.DiscNumber == 1));
        Assert.All(one.Files, f => Assert.True(File.Exists(f), f));
        Assert.False(Directory.Exists(Path.Combine(album, "Disk 1")));
        Assert.Equal(1, await keeper.ArrangeAsync());
        Assert.Equal(Path.Combine(album, "Disk 1"), library.All.Single(r => r.DiscNumber == 1).Folder);
        Assert.Empty(Directory.GetFiles(album));
    }

    [Fact]
    public async Task A_set_whose_folder_the_owner_has_renamed_is_left_there()
    {
        var album = await TogetherAsync(74, "Moved Set", "22222222-0000-4000-8000-000000001300");
        var theirs = album + " - mine";
        Directory.Move(album, theirs);
        foreach (var record in library.All)
        {
            record.Folder = theirs;
            record.Files = [.. record.Files.Select(f => Path.Combine(theirs, Path.GetFileName(f)))];
        }
        Assert.Equal(0, await keeper.ArrangeAsync());
        Assert.Equal(4, Directory.GetFiles(theirs, "*.flac").Length);
    }

    [Fact]
    public async Task A_removed_disc_takes_only_its_own_files_and_is_read_again_when_put_in_again()
    {
        var album = await TogetherAsync(76, "Unwanted Set", "22222222-0000-4000-8000-000000001400");
        File.WriteAllText(Path.Combine(album, "notes.txt"), "the owner's own");
        var one = library.All.Single(r => r.DiscNumber == 1);
        var two = library.All.Single(r => r.DiscNumber == 2);
        var binned = new List<string>();
        void Bin(IReadOnlyList<string> files)
        {
            binned.AddRange(files.Select(f => Path.GetFileName(f)));
            foreach (var file in files) File.Delete(file);
        }

        // The other disc's songs, cue sheet, log and cover stay.
        await keeper.RemoveAsync(one, Bin, TestContext.Current.CancellationToken);
        Assert.Equal(["1-01 Unwanted Set One.flac", "1-02 Unwanted Set Two.flac", "Unwanted Set (disc 1).cue", "Unwanted Set (disc 1).log"], binned.Order());
        Assert.Same(two, Assert.Single(library.All));
        Assert.All(two.Files, f => Assert.True(File.Exists(f), f));
        Assert.True(File.Exists(Path.Combine(album, "cover.jpg")));
        Assert.DoesNotContain(keeper.Jobs, j => j.Disc?.DiscId == one.DiscId);

        // The last one takes the cover as well, and nothing that isn't CD Keeper's.
        await keeper.RemoveAsync(two, Bin, TestContext.Current.CancellationToken);
        Assert.Contains("cover.jpg", binned);
        Assert.Empty(library.All);
        Assert.Equal(["notes.txt"], Directory.GetFiles(album).Select(Path.GetFileName));

        first.Insert(Disc(76, "Unwanted Set", disc: 1, discs: 2, release: "22222222-0000-4000-8000-000000001400"));
        await keeper.IdleAsync();
        Assert.Equal(Stage.Done, keeper.Jobs[0].Stage);
        Assert.Equal(Path.Combine(album, "Disk 1"), Assert.Single(library.All).Folder);
    }

    [Fact]
    public async Task Removing_can_keep_the_files_and_a_disc_whose_files_wont_go_stays_listed()
    {
        first.Insert(Disc(78, "Kept Files"));
        await keeper.IdleAsync();
        var record = Assert.Single(library.All);
        await Assert.ThrowsAsync<IOException>(() => keeper.RemoveAsync(record, _ => { }, TestContext.Current.CancellationToken));
        Assert.Same(record, Assert.Single(library.All));
        await keeper.RemoveAsync(record, null, TestContext.Current.CancellationToken);
        Assert.Empty(library.All);
        Assert.All(record.Files, f => Assert.True(File.Exists(f), f));
        // Gone from the list already: asked for twice, it says so.
        await Assert.ThrowsAsync<IOException>(() => keeper.RemoveAsync(record, null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_most_recent_discs_are_listed_first_and_only_so_many_of_them()
    {
        var start = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        DiscRecord Record(int minute, DiscStanding standing) => new() { DiscId = $"disc-{minute}", When = start.AddMinutes(minute), Standing = standing, Title = $"Album {minute}" };
        // Not in the order they were kept, as when one is tagged again.
        var kept = Enumerable.Range(0, 30).Select(n => Record(n * 7 % 30, n * 7 % 30 % 10 == 3 ? DiscStanding.NeedsTags : DiscStanding.Kept)).ToList();
        var own = new Library(null, kept);
        Assert.Equal(27, own.Count(DiscStanding.Kept));
        Assert.Equal(["Album 29", "Album 28", "Album 27", "Album 26", "Album 25", "Album 24", "Album 22"], own.Recent(7, DiscStanding.Kept).Select(r => r.Title));
        var all = own.Recent(0, DiscStanding.Kept, DiscStanding.NeedsTags);
        Assert.Equal(30, all.Count);
        Assert.Equal(all.OrderByDescending(r => r.When), all);
        Assert.Equal(27, own.Recent(500, DiscStanding.Kept).Count);
        Assert.Equal(20, new Settings().ListLength);
    }

    [Fact]
    public async Task Removing_an_album_leaves_no_empty_folders()
    {
        first.Insert(Disc(79, "Gone Album"));
        await keeper.IdleAsync();
        var record = Assert.Single(library.All);
        await keeper.RemoveAsync(record, files => { foreach (var file in files) File.Delete(file); }, TestContext.Current.CancellationToken);
        Assert.False(Directory.Exists(Path.Combine(store.Settings.MusicFolder, "Ada Band")));
        Assert.True(Directory.Exists(store.Settings.MusicFolder));
    }

    /// <summary>music-id's answer with the releases of several answers in one, in this order.</summary>
    private static string Either(params string[] answers)
    {
        var results = answers.Select(a => System.Text.Json.JsonDocument.Parse(a).RootElement.GetProperty("results")[0].GetRawText());
        return $$"""{ "discid": "", "results": [ {{string.Join(",", results)}} ], "licenses": { "musicbrainz": "CC0-1.0" } }""";
    }

    [Fact]
    public async Task Discs_of_a_set_sold_on_their_own_too_are_named_as_the_set_once_another_disc_of_it_says_so()
    {
        const string Set = "22222222-0000-4000-8000-000000000500";
        // Discs 1 and 2 were sold on their own first, with the same table of contents; disc 3 is only in the set.
        var discs = Enumerable.Range(1, 3).Select(n => Disc((uint)(50 + n), "Box Set", disc: n, discs: 3, release: Set)).ToList();
        for (var n = 1; n <= 2; n++)
        {
            var id = DiscIds.MusicBrainz(discs[n - 1].Layout);
            releases[id] = Either(Release($"Volume {n}", $"22222222-0000-4000-8000-00000000060{n}", 1, 1), releases[id]);
        }
        first.Insert(discs[0]);
        await keeper.IdleAsync();
        Assert.Equal("Volume 1", Assert.Single(library.All).Title);
        Assert.Equal(2, library.All[0].Choices);
        first.Insert(discs[2]);
        await keeper.IdleAsync();
        // The one before is the set's too, and the next is known for it at once.
        Assert.Equal(["Box Set", "Box Set"], library.All.Select(r => r.Title));
        Assert.Contains("Tagged again, as disc 1 of the set it was kept with.", library.All.Single(r => r.DiscNumber == 1).Result);
        first.Insert(discs[1]);
        await keeper.IdleAsync();
        Assert.Equal([1, 2, 3], library.DiscsOf(Set));
        Assert.Equal(["Disk 1", "Disk 2", "Disk 3"], library.All.OrderBy(r => r.DiscNumber).Select(r => Path.GetFileName(r.Folder)));
        var album = Assert.Single(library.All.Select(r => Path.GetDirectoryName(r.Folder)!).Distinct());
        Assert.Equal(6, Directory.GetFiles(album, "*.flac", SearchOption.AllDirectories).Length);
        Assert.False(Directory.Exists(Path.Combine(store.Settings.MusicFolder, "Ada Band", "Volume 1 (1997)")));
    }

    [Fact]
    public async Task A_disc_said_by_hand_to_be_the_one_sold_on_its_own_stays_so()
    {
        const string Set = "22222222-0000-4000-8000-000000000510";
        var one = Disc(54, "Other Set", disc: 1, discs: 2, release: Set);
        var two = Disc(55, "Other Set", disc: 2, discs: 2, release: Set);
        var id = DiscIds.MusicBrainz(one.Layout);
        releases[id] = Either(Release("Alone", "22222222-0000-4000-8000-000000000610", 1, 1), releases[id]);
        first.Insert(one);
        await keeper.IdleAsync();
        keeper.Confirm(Assert.Single(library.All));
        first.Insert(two);
        await keeper.IdleAsync();
        Assert.Equal(["Alone", "Other Set"], library.All.Select(r => r.Title).Order());
    }

    [Fact]
    public async Task Saying_one_disc_is_a_sets_names_the_others_kept_with_it_too()
    {
        // Every disc of the set was sold on its own as well, so none of them says it's the set's: the owner does, once.
        const string Set = "22222222-0000-4000-8000-000000000520";
        var discs = Enumerable.Range(1, 2).Select(n => Disc((uint)(60 + n), "Two Set", disc: n, discs: 2, release: Set)).ToList();
        for (var n = 1; n <= 2; n++)
        {
            var id = DiscIds.MusicBrainz(discs[n - 1].Layout);
            releases[id] = Either(Release($"Single {n}", $"22222222-0000-4000-8000-00000000062{n}", 1, 1), releases[id]);
            first.Insert(discs[n - 1]);
            await keeper.IdleAsync();
        }
        Assert.Equal(["Single 1", "Single 2"], library.All.Select(r => r.Title).Order());
        var two = library.All.Single(r => r.Title == "Single 2");
        var client = new MusicIdClient(new HttpClient(new FakeWeb(Answer)), new Uri("http://127.0.0.1:7845"), null);
        var release = await client.ReleaseAsync(Set, TestContext.Current.CancellationToken);
        await keeper.RetagAsync(two, release!.Tags(2, two.DiscId)!, TestContext.Current.CancellationToken);
        Assert.Equal([1, 2], library.DiscsOf(Set));
        Assert.True(library.All.Single(r => r.DiscNumber == 2).ByHand);
        Assert.False(library.All.Single(r => r.DiscNumber == 1).ByHand);
    }

    private static List<(int Type, string Description, byte[] Image)> Pictures(string file) =>
        [.. FlacDecoder.Open(file).Metadata.Where(b => b.Type == MetadataBlock.PictureType).Select(b => MetadataBlock.ReadPicture(b.Data))];

    [Fact]
    public async Task What_the_owner_said_a_disc_is_and_the_cover_they_gave_it_stay_when_its_read_again()
    {
        var disc = Disc(57, "Wrong Album");
        first.AlwaysWrong.Add(600);
        first.Insert(disc);
        await keeper.IdleAsync();
        var record = Assert.Single(library.All);
        Assert.Equal(DiscStanding.ReadAgain, record.Standing);
        byte[] own = [.. Jpeg[..^2], 1, 2, 3, .. Jpeg[^2..]];
        var album = Tagging.ReleaseTags.Typed(record.Disc, "Right Album", "Bea Singer", "2003", [("Opening", null), ("Closing", "Cy Trio")]);
        record = await keeper.RetagAsync(record, album, TestContext.Current.CancellationToken, picked: Files.Cover.Of(own));
        Assert.Equal(own, Assert.Single(Pictures(record.Files[1])).Image);
        Assert.Equal(DiscStanding.ReadAgain, record.Standing);

        first.AlwaysWrong.Clear();
        first.Insert(disc);
        await keeper.IdleAsync();
        record = Assert.Single(library.All);
        Assert.Equal((DiscStanding.Kept, "Right Album", true), (record.Standing, record.Title, record.ByHand));
        Assert.Equal(["01 Opening.flac", "02 Closing.flac"], record.Files.Select(Path.GetFileName));
        Assert.Contains(("ARTIST", "Cy Trio"), FlacDecoder.ReadTags(record.Files[1]));
        Assert.Contains(("DATE", "2003"), FlacDecoder.ReadTags(record.Files[1]));
        Assert.Equal(own, Assert.Single(Pictures(record.Files[0])).Image);
        Assert.Equal(own, File.ReadAllBytes(Path.Combine(record.Folder, "cover.jpg")));
    }

    [Fact]
    public async Task An_album_typed_by_hand_can_go_without_the_cover_of_the_one_it_isnt()
    {
        first.Insert(Disc(58, "Not This"));
        await keeper.IdleAsync();
        var record = Assert.Single(library.All);
        Assert.Single(Pictures(record.Files[0]));
        var album = Tagging.ReleaseTags.Typed(record.Disc, "Home Tape", "Bea Singer", null, []);
        record = await keeper.RetagAsync(record, album, TestContext.Current.CancellationToken, noCover: true);
        Assert.All(record.Files, f => Assert.Empty(Pictures(f)));
        Assert.Empty(Directory.GetFiles(record.Folder, "cover.*"));
        // And again where it is, with one.
        record = await keeper.RetagAsync(record, album, TestContext.Current.CancellationToken, picked: Files.Cover.Of(Jpeg));
        Assert.All(record.Files, f => Assert.Single(Pictures(f)));
        record = await keeper.RetagAsync(record, album, TestContext.Current.CancellationToken, noCover: true);
        Assert.Empty(Directory.GetFiles(record.Folder, "cover.*"));
    }

    [Fact]
    public async Task A_disc_tagged_by_an_earlier_version_is_given_all_thats_published_of_it_and_its_art()
    {
        var drive = new FakeDrive("H:", "Strongthium Test Drive", "0011");
        var list = """{ "images": [ { "front": false, "types": ["Back"], "image": "http://coverartarchive.org/release/x/2.jpg", "thumbnails": {} } ] }""";
        HttpResponseMessage WithArt(HttpRequestMessage request, string? body) =>
            request.RequestUri!.Host == "coverartarchive.org" && request.RequestUri.Segments.Length == 3
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(list) } : Answer(request, body);
        store.Update(s => s.AllArt = false);
        using var own = new Keeper(store, library, new HttpClient(new FakeWeb(WithArt)), Path.Combine(folder, "cache"), [drive]);
        own.Start();
        drive.Insert(Disc(59, "Older Album"));
        await own.IdleAsync();
        var record = Assert.Single(library.All);
        Assert.Equal("1997 · CD", record.Published);
        Assert.Single(Pictures(record.Files[0]));
        Assert.Equal(0, own.Incomplete);

        // As version 1.0.0.10 left it.
        record.Published = "";
        var (result, audio) = (record.Result, FlacDecoder.Open(record.Files[0]).DecodeAll());
        store.Update(s => s.AllArt = true);
        Assert.Equal(1, own.Incomplete);
        Assert.Equal(1, await own.CompleteAsync());
        record = Assert.Single(library.All);
        Assert.Equal(("1997 · CD", result, false, DiscStanding.Kept), (record.Published, record.Result, record.ByHand, record.Standing));
        Assert.Equal([(3, ""), (4, "Back")], Pictures(record.Files[0]).Select(p => (p.Type, p.Description)));
        Assert.Equal(audio, FlacDecoder.Open(record.Files[0]).DecodeAll());
        Assert.Equal(0, own.Incomplete);
    }

    [Fact]
    public async Task While_a_disc_is_read_its_job_says_what_should_be_on_it_and_then_how_each_track_checked()
    {
        first.Insert(Disc(63, "Known Album"));
        await keeper.IdleAsync();
        var job = Assert.Single(keeper.Jobs);
        Assert.Equal(["Known Album One", "Known Album Two"], job.Expected!.Tracks.Select(t => t.Title));
        Assert.Equal([(1, 9), (2, 9)], job.Checks.OrderBy(c => c.Key).Select(c => (c.Key, c.Value)));
    }

    [Fact]
    public async Task A_disc_to_be_read_again_is_checked_from_its_files_when_CTDB_has_come_to_have_it()
    {
        // As version 1.0.0.10 left it: CTDB's one read of it differs in a track.
        var disc = Disc(56, "Patient Pressing");
        var toc = Ctdb.Toc(disc.Layout);
        var right = ctdbAnswers[toc];
        var entry = CheckingTests.EntryFor(disc);
        ctdbAnswers[toc] = right.Replace(entry.TrackCrcs[1].ToString("x8"), "0badcafe");
        first.Insert(disc);
        await keeper.IdleAsync();
        var record = Assert.Single(library.All);
        Assert.Equal(DiscStanding.ReadAgain, record.Standing);
        Assert.Equal(0, await keeper.CheckKeptAsync());
        Assert.NotNull(Assert.Single(library.All).CheckedAgain);

        ctdbAnswers[toc] = right;
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "cache", "ctdb"))) File.Delete(file);
        Assert.Single(library.All).CheckedAgain = DateTimeOffset.Now.AddDays(-8);
        var readBefore = first.SectorsRead;
        Assert.Equal(1, await keeper.CheckKeptAsync());
        record = Assert.Single(library.All);
        Assert.Equal(DiscStanding.Kept, record.Standing);
        Assert.True(record.Accurate);
        Assert.Equal("Every track matches CTDB (9).", record.Result);
        Assert.Equal(readBefore, first.SectorsRead);
        Assert.Contains(("CTDBTRACKCONFIDENCE", "9"), FlacDecoder.ReadTags(record.Files[1]));
        Assert.DoesNotContain(("CTDBTRACKCONFIDENCE", "0"), FlacDecoder.ReadTags(record.Files[1]));
        Assert.Contains("Checked again from the files", File.ReadAllText(Directory.GetFiles(record.Folder, "*.log").Single()));
        Assert.False(Directory.Exists(Path.Combine(store.Settings.MusicFolder, ".cd-keeper")));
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
        Assert.Equal("Disk 1", Path.GetFileName(albumFolder));

        releases[DiscIds.MusicBrainz(two.Layout)] = Release("Pair Album", Mbid, 2, 2);
        Assert.Equal(1, await keeper.RecheckAsync());
        var later = library.All.Single(r => r.DiscNumber == 2);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(albumFolder)!, "Disk 2"), later.Folder);
        Assert.Equal(["01 Pair Album One.flac", "02 Pair Album Two.flac"], later.Files.Select(Path.GetFileName));
        Assert.All(firstFiles, f => Assert.True(File.Exists(f), f));
        Assert.Single(Directory.GetFiles(later.Folder, "*.cue"));
        Assert.Single(Directory.GetFiles(later.Folder, "*.log"));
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
        Assert.Contains("01 Split Album One.flac", File.ReadAllText(Directory.GetFiles(discTwo.Folder, "*.cue").Single()));
        Assert.True(File.Exists(Path.Combine(discTwo.Folder, "cover.jpg")));
        Assert.Equal(["01 Track 1.flac", "02 Track 2.flac"], moved.Files.Select(Path.GetFileName));
        // The album typed has no cover of its own: it takes the one the disc had.
        Assert.True(File.Exists(Path.Combine(moved.Folder, "cover.jpg")));
    }
}
