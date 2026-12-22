using System.Net;
using System.Text;
using System.Text.Json;
using Strongthium.CdKeeper.Checking;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Files;
using Strongthium.CdKeeper.Flac;
using Strongthium.CdKeeper.Reading;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Tests;

/// <summary>From music-id's answer to an album on disk: tags, names, the cue sheet, the log, the cover, and the files.</summary>
public sealed class AlbumTests : IDisposable
{
    private readonly string folder = WorkFolder.Make("album");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    /// <summary>A /v1/disc answer as music-id gives it (made-up data): disc 2 of a two-disc compilation.</summary>
    public const string Answer = """
        {
          "discid": "aVnMw44UmSVZmGT.aPAXe.3uJAY-",
          "results": [
            {
              "score": 1,
              "by": "discid",
              "release": {
                "mbid": "22222222-0000-4000-8000-000000000100",
                "title": "Best Of: The Years",
                "artists": [ { "mbid": "89ad4ac3-39f7-470e-963a-56509c546377", "name": "Various Artists", "join": "", "sort_name": "Various Artists" } ],
                "date": "1997-05-21", "country": "CA", "status": "official", "language": "eng", "script": "Latn",
                "group": { "mbid": "33333333-0000-4000-8000-000000000010", "type": "album", "secondary": [ "compilation" ], "first": "1995" },
                "label": "Ada Records", "catalog": "ADA-001", "barcode": "0123456789012",
                "medium": { "position": 2, "count": 2, "format": "CD", "tracks": 2 },
                "cover": { "front": true, "url": "https://coverartarchive.org/release/22222222-0000-4000-8000-000000000100/front",
                  "thumbnails": { "250": "https://coverartarchive.org/release/22222222-0000-4000-8000-000000000100/front-250",
                    "500": "https://coverartarchive.org/release/22222222-0000-4000-8000-000000000100/front-500",
                    "1200": "https://coverartarchive.org/release/22222222-0000-4000-8000-000000000100/front-1200" } },
                "genres": [ { "name": "pop", "count": 3 } ],
                "media": [
                  { "position": 1, "count": 2, "format": "CD", "tracks": 1, "track_list": [
                    { "position": 1, "number": "1", "title": "Opening", "length": 60000, "mbid": "77777777-0000-4000-8000-000000009000",
                      "recording": { "mbid": "11111111-0000-4000-8000-000000004999", "title": "Opening" } } ] },
                  { "position": 2, "count": 2, "format": "CD", "tracks": 2, "title": "Live", "track_list": [
                    { "position": 1, "number": "1", "title": "Song One", "length": 214000, "mbid": "77777777-0000-4000-8000-000000009001",
                      "artists": [ { "mbid": "44444444-0000-4000-8000-000000000001", "name": "Ada Band", "join": " feat. ", "sort_name": "Band, Ada" },
                                   { "mbid": "44444444-0000-4000-8000-000000000002", "name": "Bea Singer", "join": "", "sort_name": "Singer, Bea" } ],
                      "recording": { "mbid": "11111111-0000-4000-8000-000000005000", "title": "Song One", "isrcs": [ "GBAAA9700001" ], "genres": [ { "name": "rock", "count": 2 } ] } },
                    { "position": 2, "number": "2", "title": "Song Two: Reprise", "length": 200000, "mbid": "77777777-0000-4000-8000-000000009002",
                      "artists": [ { "mbid": "44444444-0000-4000-8000-000000000001", "name": "Ada Band", "join": "", "sort_name": "Band, Ada" } ],
                      "recording": { "mbid": "11111111-0000-4000-8000-000000005001", "title": "Song Two: Reprise" } } ] } ]
              }
            }
          ],
          "licenses": { "musicbrainz": "CC0-1.0" }
        }
        """;

    private static AlbumTags Album() => ReleaseTags.FromDiscAnswer(JsonDocument.Parse(Answer).RootElement, "aVnMw44UmSVZmGT.aPAXe.3uJAY-").Single().Album;

    [Fact]
    public void Music_ids_answer_gives_the_discs_own_tracks_and_the_releases_tags()
    {
        var album = Album();
        Assert.True(album.Identified);
        Assert.Equal("Best Of: The Years", album.Title);
        Assert.Equal("Various Artists", album.Artist);
        Assert.True(album.Compilation);
        Assert.Equal((2, 2, "Live"), (album.DiscNumber, album.DiscTotal, album.DiscSubtitle));
        Assert.Equal(["Song One", "Song Two: Reprise"], album.Tracks.Select(t => t.Title));
        Assert.Equal("Ada Band feat. Bea Singer", album.Tracks[0].Artist);
        Assert.Equal("GBAAA9700001", album.Tracks[0].Isrc);
        Assert.Equal("1997", album.Year);
        Assert.Equal("https://coverartarchive.org/release/22222222-0000-4000-8000-000000000100/front-500", album.CoverSizes[500]);
    }

    [Fact]
    public void An_albums_cover_from_another_release_of_it_has_smaller_sizes_too()
    {
        const string group = "https://coverartarchive.org/release-group/22222222-0000-4000-8000-000000000200/front";
        var answer = Answer.Replace("\"front\": true", $"\"front\": false, \"group_url\": \"{group}\"", StringComparison.Ordinal);
        var album = ReleaseTags.FromDiscAnswer(JsonDocument.Parse(answer).RootElement, "aVnMw44UmSVZmGT.aPAXe.3uJAY-").Single().Album;
        Assert.Equal(group, album.CoverUrl);
        Assert.Equal([250, 500, 1200], album.CoverSizes.Keys.Order());
        Assert.Equal(group + "-1200", album.CoverSizes[1200]);
    }

    [Fact]
    public void Tags_are_named_as_Picard_names_them()
    {
        var album = Album();
        var tags = VorbisTags.For(album, album.Tracks[0], [("CTDBTRACKCONFIDENCE", "5")]);
        string One(string name) => Assert.Single(tags, t => t.Name == name).Value;
        Assert.Equal("Song One", One("TITLE"));
        Assert.Equal("Ada Band feat. Bea Singer", One("ARTIST"));
        Assert.Equal(["Ada Band", "Bea Singer"], tags.Where(t => t.Name == "ARTISTS").Select(t => t.Value));
        Assert.Equal("Band, Ada feat. Singer, Bea", One("ARTISTSORT"));
        Assert.Equal("Various Artists", One("ALBUMARTIST"));
        Assert.Equal(("1", "2", "2", "2"), (One("TRACKNUMBER"), One("TRACKTOTAL"), One("DISCNUMBER"), One("DISCTOTAL")));
        Assert.Equal("1997-05-21", One("DATE"));
        Assert.Equal("1995", One("ORIGINALYEAR"));
        Assert.Equal("rock", One("GENRE"));          // the recording's own, before the release's
        Assert.Equal(["album", "compilation"], tags.Where(t => t.Name == "RELEASETYPE").Select(t => t.Value));
        Assert.Equal("1", One("COMPILATION"));
        Assert.Equal("11111111-0000-4000-8000-000000005000", One("MUSICBRAINZ_TRACKID"));
        Assert.Equal("77777777-0000-4000-8000-000000009001", One("MUSICBRAINZ_RELEASETRACKID"));
        Assert.Equal("22222222-0000-4000-8000-000000000100", One("MUSICBRAINZ_ALBUMID"));
        Assert.Equal(2, tags.Count(t => t.Name == "MUSICBRAINZ_ARTISTID"));
        Assert.Equal("aVnMw44UmSVZmGT.aPAXe.3uJAY-", One("MUSICBRAINZ_DISCID"));
        Assert.Equal("5", One("CTDBTRACKCONFIDENCE"));
        Assert.DoesNotContain(tags, t => t.Name == "DISCSUBTITLE" && t.Value.Length == 0);
    }

    [Fact]
    public void Names_follow_the_patterns_and_are_safe_for_Windows()
    {
        var settings = new Settings { MusicFolder = @"D:\Music" };
        var album = Album();
        Assert.Equal(@"D:\Music\Various Artists\Best Of - The Years (1997)\Disk 2", AlbumNames.Folder(settings, album));
        Assert.Equal("02 Song Two - Reprise", AlbumNames.FileName(settings, album, album.Tracks[1]));
        // Without folders for a set's discs, and with the disc in the album's folder already.
        var flat = new Settings { MusicFolder = @"D:\Music", DiscFolderPattern = "" };
        Assert.Equal(@"D:\Music\Various Artists\Best Of - The Years (1997)", AlbumNames.Folder(flat, album));
        Assert.Equal("2-02 Song Two - Reprise", AlbumNames.FileName(flat, album, album.Tracks[1]));
        var own = new Settings { MusicFolder = @"D:\Music", FolderPattern = @"{album}\CD{disc}" };
        Assert.Equal(@"D:\Music\Best Of - The Years\CD2", AlbumNames.Folder(own, album));
        var single = album with { DiscTotal = 1, Date = null, Artists = [new Credit("AC/DC")] };
        Assert.Equal(@"D:\Music\AC-DC\Best Of - The Years", AlbumNames.Folder(settings, single));
        Assert.Equal("01 Song One", AlbumNames.FileName(settings, single, album.Tracks[0]));
        Assert.Equal("_CON", AlbumNames.Safe("CON"));
        Assert.Equal("Why_", AlbumNames.Safe("Why?..."));
        Assert.Equal(120, AlbumNames.Safe(new string('a', 300)).Length);
        Assert.Equal("Best Of - The Years (disc 2)", AlbumNames.DiscName(album));
    }

    [Fact]
    public void A_disc_music_id_doesnt_know_keeps_its_CD_Text()
    {
        var plain = FakeDisc.OfLengths(10, 10);
        var disc = new DiscInfo(plain.Layout, CdText.Read(CdText.Write(new Dictionary<int, string> { [0] = "First Album", [2] = "Song Two" }, new Dictionary<int, string> { [0] = "Ada Band" }, 2)), null, new Dictionary<int, string>());
        var album = ReleaseTags.Unknown(disc);
        Assert.False(album.Identified);
        Assert.Equal(("First Album", "Ada Band"), (album.Title, album.Artist));
        Assert.Equal(["Track 1", "Song Two"], album.Tracks.Select(t => t.Title));
        var bare = ReleaseTags.Unknown(new DiscInfo(plain.Layout, null, null, new Dictionary<int, string>()));
        Assert.StartsWith("Unknown album ", bare.Title);
        Assert.Equal("Unknown artist", bare.Artist);
    }

    [Fact]
    public void The_cue_sheet_puts_each_pregap_at_the_end_of_the_file_before()
    {
        var layout = new DiscLayout([new TrackEntry(1, 0), new TrackEntry(2, 1500, PreEmphasis: true)], 3000);
        var disc = new DiscInfo(layout, null, null, new Dictionary<int, string>());
        var album = Album() with { DiscTotal = 1 };
        var cue = CueSheet.Write(album, disc, ["01 Song One.flac", "02 Song Two.flac"], new Dictionary<(int, int), int> { [(1, 1)] = 0, [(2, 0)] = 1350, [(2, 1)] = 1500 },
            "0123456789012", new Dictionary<int, string> { [1] = "GBAAA9700001" });
        Assert.Contains("CATALOG 0123456789012", cue);
        Assert.Contains("PERFORMER \"Various Artists\"", cue);
        var lines = cue.Split(Environment.NewLine);
        var file2 = Array.IndexOf(lines, "FILE \"02 Song Two.flac\" WAVE");
        Assert.Equal("    INDEX 00 00:18:00", lines[file2 - 1]);   // 150 sectors before the end of track 1's file
        Assert.Equal("    INDEX 01 00:00:00", lines[file2 + 1]);
        Assert.Contains("    ISRC GBAAA9700001", cue);
        Assert.Contains("    FLAGS PRE", cue);
    }

    private sealed class FakeWeb(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(string Url, string? Body)> Asked { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add((request.RequestUri!.ToString(), request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return answer(request);
        }
    }

    [Fact]
    public async Task Music_id_is_asked_about_the_disc_by_its_table_of_contents()
    {
        var web = new FakeWeb(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answer, Encoding.UTF8, "application/json") });
        var client = new MusicIdClient(new HttpClient(web), new Uri("http://127.0.0.1:7845"), null);
        var matches = await client.DiscAsync([1, 2, 31200, 150, 16200], "aVnMw44UmSVZmGT.aPAXe.3uJAY-", TestContext.Current.CancellationToken);
        Assert.Equal("Best Of: The Years", Assert.Single(matches).Album.Title);
        var (url, body) = Assert.Single(web.Asked);
        Assert.Equal("http://127.0.0.1:7845/v1/disc", url);
        Assert.Contains("\"toc\":[1,2,31200,150,16200]", body);

        var older = new MusicIdClient(new HttpClient(new FakeWeb(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":\"not found\"}") })), new Uri("http://127.0.0.1:7845"), null);
        var exception = await Assert.ThrowsAsync<MusicIdException>(() => older.DiscAsync([1, 1, 300, 150], "x", TestContext.Current.CancellationToken));
        Assert.Contains("older than its disc lookups", exception.Message);
    }

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xC0, 0, 17, 8, 0x04, 0xB0, 0x04, 0xB0, 3, .. new byte[9], 0xFF, 0xD9];

    [Fact]
    public async Task The_rest_of_a_releases_art_goes_in_the_files_named_by_what_it_shows()
    {
        const string Mbid = "22222222-0000-4000-8000-000000000100";
        var list = $$"""
            { "images": [
              { "front": true, "types": ["Front"], "image": "http://coverartarchive.org/release/{{Mbid}}/1.jpg", "thumbnails": { "1200": "http://coverartarchive.org/release/{{Mbid}}/1-1200.jpg" } },
              { "front": false, "types": ["Back", "Spine"], "image": "http://coverartarchive.org/release/{{Mbid}}/2.jpg", "thumbnails": { "500": "http://coverartarchive.org/release/{{Mbid}}/2-500.jpg", "1200": "http://coverartarchive.org/release/{{Mbid}}/2-1200.jpg" } },
              { "front": false, "types": ["Booklet"], "image": "http://coverartarchive.org/release/{{Mbid}}/3.jpg", "thumbnails": { "500": "http://coverartarchive.org/release/{{Mbid}}/3-500.jpg" } },
              { "front": false, "types": ["Booklet"], "image": "http://coverartarchive.org/release/{{Mbid}}/4.jpg", "thumbnails": { "500": "http://coverartarchive.org/release/{{Mbid}}/4-500.jpg" } },
              { "front": false, "types": ["Medium"], "image": "http://coverartarchive.org/release/{{Mbid}}/5.jpg", "thumbnails": {} },
              { "front": false, "types": ["Medium", "Raw/Unedited"], "image": "http://coverartarchive.org/release/{{Mbid}}/6.jpg", "thumbnails": {} },
              { "front": false, "types": ["Obi"], "image": "http://elsewhere.example/7.jpg", "thumbnails": {} } ] }
            """;
        var asked = new List<string>();
        var web = new FakeWeb(request =>
        {
            lock (asked) asked.Add(request.RequestUri!.AbsoluteUri);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = request.RequestUri!.AbsolutePath.EndsWith(Mbid, StringComparison.Ordinal) ? new StringContent(list) : new ByteArrayContent(Jpeg) };
        });
        var art = await new CoverClient(new HttpClient(web), folder).OthersAsync(Mbid, 800, TestContext.Current.CancellationToken);
        Assert.Equal([(4, "Back"), (5, "Booklet"), (5, "Booklet 2"), (6, "Disc")], art.Select(a => (a.Type, a.Name)));
        // At the size nearest the setting, and only from the Archive, over https.
        Assert.Contains($"https://coverartarchive.org/release/{Mbid}/2-500.jpg", asked);
        Assert.All(asked, a => Assert.StartsWith("https://coverartarchive.org/", a));
        var pictures = (new Cover(Jpeg, Jpeg) { Others = art }).Pictures().ToList();
        Assert.Equal([3, 4, 5, 5, 6], pictures.Select(p => (int)p.Data[3]));
        Assert.Null(Cover.Of("not a picture"u8.ToArray()));
    }

    [Fact]
    public async Task A_cover_is_fetched_once_at_the_size_wanted()
    {
        var web = new FakeWeb(request => request.RequestUri!.ToString().EndsWith("/front-500") || request.RequestUri.ToString().EndsWith("/front")
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Jpeg) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        var covers = new CoverClient(new HttpClient(web), folder);
        var cover = await covers.GetAsync(Album(), 800, TestContext.Current.CancellationToken);
        Assert.NotNull(cover);
        Assert.Equal(["/front", "/front-500"], web.Asked.Select(a => a.Url[a.Url.LastIndexOf('/')..]));
        await covers.GetAsync(Album(), 800, TestContext.Current.CancellationToken);
        Assert.Equal(2, web.Asked.Count);   // kept, not fetched again
        await covers.GetAsync(Album(), 1200, TestContext.Current.CancellationToken);
        Assert.EndsWith("/front-1200", web.Asked[^1].Url);   // not there: the next size down, not the whole image
        Assert.Equal(3, web.Asked.Count);
        Assert.Null(await covers.GetAsync(Album() with { CoverUrl = null }, 800, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_read_is_written_as_an_album_each_file_the_discs_own_audio()
    {
        var plain = FakeDisc.OfLengths(4, 3);
        var drive = new FakeDrive("F:");
        drive.Insert(plain);
        var info = DiscReading.Read(drive)!;
        using var rip = DiscRipper.Read(drive, info, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        var settings = new Settings { MusicFolder = folder };
        var album = Album();
        var cover = new Cover(Jpeg, Jpeg);
        var written = AlbumWriter.Write(new RipAudio(rip), drive, rip, album, cover, settings, null, TestContext.Current.CancellationToken);

        Assert.False(written.SetAside);
        Assert.Equal("Disk 2", Path.GetFileName(written.Folder));
        Assert.Equal(["01 Song One.flac", "02 Song Two - Reprise.flac"], written.Files.Select(Path.GetFileName));
        var truth = new TruthAudio(plain);
        foreach (var (file, track) in written.Files.Zip(plain.Layout.Tracks))
        {
            var decoder = FlacDecoder.Open(file);
            var (first, end) = AlbumWriter.Range(plain.Layout, track);
            var expected = new byte[(end - first) * 4];
            truth.Read(first, expected);
            Assert.Equal(expected, decoder.DecodeAll());
            var tags = MetadataBlock.ReadVorbisComment(decoder.Metadata.Single(b => b.Type == MetadataBlock.VorbisCommentType).Data, out var vendor);
            Assert.StartsWith("Strongthium CD Keeper", vendor);
            Assert.Contains(("ALBUM", "Best Of: The Years"), tags);
            Assert.Single(decoder.Metadata, b => b.Type == MetadataBlock.PictureType);
            Assert.Equal(AlbumWriter.Padding, decoder.Metadata.Single(b => b.Type == MetadataBlock.PaddingType).Data.Length);
        }
        Assert.True(File.Exists(Path.Combine(written.Folder, "cover.jpg")));
        Assert.Contains("FILE \"01 Song One.flac\" WAVE", File.ReadAllText(written.CueSheet!));
        Assert.Contains("CTDB                not asked", File.ReadAllText(written.Log));
        Assert.Empty(Directory.GetFiles(written.Folder, "*.cd-keeper"));

        // The same disc again: never written over, set aside beside it.
        var again = AlbumWriter.Write(new RipAudio(rip), drive, rip, album, null, settings, null, TestContext.Current.CancellationToken);
        Assert.True(again.SetAside);
        Assert.EndsWith(" (copy 2)", again.Folder);
    }
}

/// <summary>Checking a kept album later, from its files rather than the disc.</summary>
public sealed class CheckLaterTests : IDisposable
{
    private readonly string folder = WorkFolder.Make("later");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void An_albums_files_check_against_CTDB_as_the_read_did()
    {
        var disc = FakeDisc.OfLengths(20, 15, 25);
        var drive = new FakeDrive("F:") { ReadOffset = 12 };
        drive.Insert(disc);
        var info = DiscReading.Read(drive)!;
        using var rip = DiscRipper.Read(drive, info, new ReadOptions { ReadOffset = 12 }, cancel: TestContext.Current.CancellationToken);
        var album = ReleaseTags.Unknown(info);
        var written = AlbumWriter.Write(new RipAudio(rip), drive, rip, album, null, new Settings { MusicFolder = folder }, null, TestContext.Current.CancellationToken);

        var entries = new[] { CheckingTests.EntryFor(disc) };
        using var filed = new FiledAudio(info.Layout, written.Files, Path.Combine(folder, "check.audio"));
        var fromFiles = CtdbCheck.Check(filed, entries);
        Assert.True(fromFiles.Accurate);
        var fromRead = CtdbCheck.Check(new RipAudio(rip), entries);
        Assert.Equal(fromRead.Tracks, fromFiles.Tracks);
        Assert.Equal(fromRead.DiscCrc, fromFiles.DiscCrc);
    }
}

/// <summary>Tagging a kept album again, without the disc.</summary>
public sealed class RetagTests : IDisposable
{
    private readonly string folder = WorkFolder.Make("retag");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Files_deleted_for_good_go_all_or_none_and_a_network_has_no_Recycle_Bin()
    {
        string[] files = [Path.Combine(folder, "01.flac"), Path.Combine(folder, "02.flac")];
        foreach (var file in files) File.WriteAllText(file, "song");
        using (File.Open(files[1], FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<IOException>(() => RecycleBin.DeleteForGood(files));
        Assert.All(files, f => Assert.True(File.Exists(f), f));
        RecycleBin.DeleteForGood(files);
        Assert.Empty(Directory.GetFiles(folder));
        Assert.False(RecycleBin.Takes([@"\\server.invalid\music\01.flac"]));
    }

    [Fact]
    public void An_album_is_tagged_again_in_place_its_audio_untouched_and_named_anew()
    {
        var disc = FakeDisc.OfLengths(4, 3);
        var drive = new FakeDrive("F:");
        drive.Insert(disc);
        var info = DiscReading.Read(drive)!;
        using var rip = DiscRipper.Read(drive, info, new ReadOptions(), cancel: TestContext.Current.CancellationToken);
        var settings = new Settings { MusicFolder = folder };
        var verification = new Verification(new CtdbLookup(CtdbAnswer.Found, []), new DiscCheck(0, [new TrackCheck(1, 1, 7), new TrackCheck(2, 2, 7)], 3, 7), null, []);
        var unknown = AlbumWriter.Write(new RipAudio(rip), drive, rip, ReleaseTags.Unknown(info), null, settings, verification, TestContext.Current.CancellationToken);
        var audioBefore = unknown.Files.Select(f => FlacDecoder.Open(f).DecodeAll()).ToList();
        var sizesBefore = unknown.Files.Select(f => new FileInfo(f).Length).ToList();

        var album = ReleaseTags.FromDiscAnswer(JsonDocument.Parse(AlbumTests.Answer).RootElement, info.DiscId).Single().Album with { DiscTotal = 1 };
        var written = Retagger.Retag(unknown.Files, info, album, null, settings, rip.Codes.Indexes);

        Assert.Equal(Path.Combine(folder, "Various Artists", "Best Of - The Years (1997)"), written.Folder);
        Assert.Equal(["01 Song One.flac", "02 Song Two - Reprise.flac"], written.Files.Select(Path.GetFileName));
        Assert.False(Directory.Exists(Path.Combine(folder, "Unknown artist")));
        for (var i = 0; i < written.Files.Count; i++)
        {
            var decoder = FlacDecoder.Open(written.Files[i]);
            Assert.Equal(audioBefore[i], decoder.DecodeAll());
            Assert.Equal(sizesBefore[i], new FileInfo(written.Files[i]).Length);   // in the room there was: written in place
            var tags = MetadataBlock.ReadVorbisComment(decoder.Metadata.Single(b => b.Type == MetadataBlock.VorbisCommentType).Data, out _);
            Assert.Contains(("ALBUM", "Best Of: The Years"), tags);
            Assert.Contains(("CTDBTRACKCONFIDENCE", "7"), tags);
        }
        Assert.Contains("FILE \"01 Song One.flac\" WAVE", File.ReadAllText(written.CueSheet!));
        Assert.True(File.Exists(written.Log));
        Assert.Single(Directory.GetFiles(written.Folder, "*.cue"));
    }

    [Fact]
    public void Tags_bigger_than_the_room_are_written_with_a_new_copy_of_the_file()
    {
        var disc = FakeDisc.OfLengths(2);
        var audio = new byte[disc.Layout.LeadOut * Cd.SectorBytes];
        for (var s = 0; s < disc.Layout.LeadOut; s++) disc.Sector(s, 0, audio.AsSpan(s * Cd.SectorBytes, Cd.SectorBytes));
        var path = Path.Combine(folder, "one.flac");
        using (var file = File.Create(path))
        using (var encoder = new FlacEncoder(file, [MetadataBlock.Padding(16)]))
            encoder.Write(audio);
        var big = MetadataBlock.Picture([0xFF, 0xD8, .. new byte[50_000]]);
        Retagger.Rewrite(path, [MetadataBlock.VorbisComment("v", [("TITLE", "Song")]), big]);
        var decoder = FlacDecoder.Open(path);
        Assert.Equal(audio, decoder.DecodeAll());
        Assert.Single(decoder.Metadata, b => b.Type == MetadataBlock.PictureType);
        Assert.Equal(AlbumWriter.Padding, decoder.Metadata.Single(b => b.Type == MetadataBlock.PaddingType).Data.Length);
        Assert.False(File.Exists(path + ".cd-keeper"));
    }
}
