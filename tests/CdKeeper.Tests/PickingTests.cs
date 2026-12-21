using System.Net;
using System.Text;
using System.Text.Json;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Tests;

/// <summary>Picking a release by hand: music-id's search and releases, and how well each disc of a release fits the
/// disc in hand.</summary>
public sealed class PickingTests
{
    private sealed class FakeServer(Func<HttpRequestMessage, string?, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(string Url, string? Body)> Asked { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Asked.Add((request.RequestUri!.ToString(), body));
            return answer(request, body);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    // A search by album: each result is one release, with its whole track list. Made-up data.
    private const string Search = """
        { "results": [
            { "score": 0.98, "by": "text", "releases": [ {
                "mbid": "22222222-0000-4000-8000-000000000500", "title": "First Album", "artists": [ { "name": "Ada Band", "join": "" } ],
                "date": "1997-05-21", "country": "GB", "label": "Ada Records", "catalog": "ADA-002", "barcode": "0123456789029",
                "media": [ { "position": 1, "count": 1, "format": "CD", "tracks": 2, "track_list": [
                  { "position": 1, "title": "Song One", "length": 4000 }, { "position": 2, "title": "Song Two", "length": 3000 } ] } ] } ] },
            { "score": 0.9, "by": "text", "releases": [ {
                "mbid": "22222222-0000-4000-8000-000000000600", "title": "First Album", "artists": [ { "name": "Ada Band", "join": "" } ],
                "date": "2011", "country": "US",
                "media": [ { "position": 1, "count": 2, "format": "CD", "tracks": 3, "track_list": [
                    { "position": 1, "title": "Song One", "length": 4000 }, { "position": 2, "title": "Song Two", "length": 3000 }, { "position": 3, "title": "Bonus", "length": 9000 } ] },
                  { "position": 2, "count": 2, "format": "CD", "tracks": 2, "title": "Live", "track_list": [
                    { "position": 1, "title": "Song One (live)", "length": 9000 }, { "position": 2, "title": "Song Two (live)" } ] } ] } ] }
          ], "licenses": { "musicbrainz": "CC0-1.0" } }
        """;

    [Fact]
    public async Task A_search_by_album_asks_music_id_with_the_album_and_artist_and_lists_each_release_with_its_discs()
    {
        var server = new FakeServer((_, _) => Json(Search));
        var client = new MusicIdClient(new HttpClient(server), new Uri("http://127.0.0.1:7845"), null);
        var choices = await client.SearchAlbumAsync("Ada Band", "First Album", TestContext.Current.CancellationToken);

        var (url, body) = Assert.Single(server.Asked);
        Assert.Equal("http://127.0.0.1:7845/v1/search", url);
        using (var sent = JsonDocument.Parse(body!))
        {
            Assert.Equal("First Album", sent.RootElement.GetProperty("album").GetString());
            Assert.Equal("Ada Band", sent.RootElement.GetProperty("artist").GetString());
            Assert.False(sent.RootElement.TryGetProperty("title", out _));
        }

        Assert.Equal(["22222222-0000-4000-8000-000000000500", "22222222-0000-4000-8000-000000000600"], choices.Select(c => c.Mbid));
        var first = choices[0];
        Assert.Equal(("First Album", "Ada Band", "1997-05-21", "GB", "0123456789029"), (first.Title, first.Artist, first.Date, first.Country, first.Barcode));
        var two = choices[1].Media;
        Assert.Equal([1, 2], two.Select(m => m.Position));
        Assert.Equal("Live", two[1].Title);
        Assert.Equal([9000, null], two[1].Lengths);
    }

    [Fact]
    public void A_disc_of_a_release_fits_the_disc_in_hand_only_with_as_many_tracks_and_closer_the_nearer_their_lengths()
    {
        // Two tracks of 4 s and 3 s.
        var layout = FakeDisc.OfLengths(4, 3).Layout;
        var choices = ReleaseChoice.FromAnswer(JsonDocument.Parse(Search).RootElement);
        Assert.Equal(0, ReleaseChoice.Distance(choices[0].Media[0], layout)!.Value, 3);
        Assert.Null(ReleaseChoice.Distance(choices[1].Media[0], layout));        // three tracks
        Assert.Equal(5, ReleaseChoice.Distance(choices[1].Media[1], layout)!.Value, 3);   // 9 s against 4 s; the other has no length

        // The disc picked is the one tagged: the second disc of the second release.
        var tags = choices[1].Tags(2, "disc-id")!;
        Assert.Equal((2, 2, "Live"), (tags.DiscNumber, tags.DiscTotal, tags.DiscSubtitle));
        Assert.Equal(["Song One (live)", "Song Two (live)"], tags.Tracks.Select(t => t.Title));
    }

    [Fact]
    public async Task A_release_asked_for_by_its_MBID_is_none_when_music_id_hasnt_it()
    {
        var server = new FakeServer((request, _) => request.RequestUri!.AbsolutePath.EndsWith("000000000500", StringComparison.Ordinal)
            ? Json("{ \"release\": " + JsonDocument.Parse(Search).RootElement.GetProperty("results")[0].GetProperty("releases")[0].GetRawText() + " }")
            : Json("""{ "error": "no release" }""", HttpStatusCode.NotFound));
        var client = new MusicIdClient(new HttpClient(server), new Uri("http://127.0.0.1:7845"), null);
        var found = await client.ReleaseAsync("22222222-0000-4000-8000-000000000500", TestContext.Current.CancellationToken);
        Assert.Equal("First Album", found!.Title);
        Assert.Equal("mbid", found.By);
        Assert.Null(await client.ReleaseAsync("22222222-0000-4000-8000-000000000999", TestContext.Current.CancellationToken));
        Assert.Equal("http://127.0.0.1:7845/v1/release/22222222-0000-4000-8000-000000000500", server.Asked[0].Url);
    }

    [Theory]
    [InlineData("https://musicbrainz.org/release/22222222-0000-4000-8000-000000000500", "22222222-0000-4000-8000-000000000500")]
    [InlineData("  22222222-0000-4000-8000-00000000050A ", "22222222-0000-4000-8000-00000000050a")]
    [InlineData("First Album", null)]
    public void A_pasted_MusicBrainz_address_gives_its_MBID(string text, string? mbid) => Assert.Equal(mbid, ReleaseChoice.MbidIn(text));

    [Fact]
    public void Details_typed_by_hand_tag_every_track_with_blanks_numbered()
    {
        var disc = new DiscInfo(FakeDisc.OfLengths(4, 3, 2).Layout, null, "0123456789012", new Dictionary<int, string> { [2] = "GBAAA9700002" });
        var album = ReleaseTags.Typed(disc, " First Album ", "Ada Band", "1997", [("Song One", null), ("", "Bea Singer")]);
        Assert.Equal(("First Album", "Ada Band", "1997"), (album.Title, album.Artist, album.Year));
        Assert.Equal(["Song One", "Track 2", "Track 3"], album.Tracks.Select(t => t.Title));
        Assert.Equal(["Ada Band", "Bea Singer", "Ada Band"], album.Tracks.Select(t => t.Artist));
        Assert.Equal("GBAAA9700002", album.Tracks[1].Isrc);
        Assert.Equal("0123456789012", album.Barcode);
        Assert.True(album.Identified);
        Assert.Null(ReleaseTags.Typed(disc, "A", "B", "97", []).Date);
    }
}
