using System.Net;
using System.Text;

namespace Strongthium.CdKeeper.Tests;

/// <summary>The music-id client against made-up answers, in the shape music-id gives them.</summary>
public sealed class MusicIdClientTests
{
    private sealed class FakeServer(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private const string Ready = """
        { "version": "1.0.0.9", "ready": true,
          "data": { "musicbrainz": { "export": "20261205-002220", "recordings": 5, "releases": 7, "disc_ids": 2 }, "acoustid": { "through": "2026-12-05", "fingerprints": 9 }, "refreshing": false },
          "sources": [], "update": {} }
        """;

    [Fact]
    public async Task A_server_with_disc_lookups_says_how_many_disc_IDs_it_knows()
    {
        var server = new FakeServer(_ => Json(Ready));
        var client = new MusicIdClient(new HttpClient(server), new Uri("http://127.0.0.1:7845"), "test-key-0123456789");
        var status = await client.StatusAsync(TestContext.Current.CancellationToken);
        Assert.Equal("1.0.0.9", status.Version);
        Assert.True(status.Ready);
        Assert.Equal("20261205-002220", status.Export);
        Assert.Equal(2, status.DiscIds);
        Assert.True(status.HasDiscLookups);
        var asked = Assert.Single(server.Asked);
        Assert.Equal("http://127.0.0.1:7845/v1/status", asked.RequestUri!.ToString());
        Assert.Equal("test-key-0123456789", asked.Headers.GetValues("X-Api-Key").Single());
    }

    [Fact]
    public async Task An_older_server_has_no_disc_lookups_and_a_building_one_says_what_its_doing()
    {
        var older = new MusicIdClient(new HttpClient(new FakeServer(_ => Json(Ready.Replace(", \"disc_ids\": 2", "")))), new Uri("http://127.0.0.1:7845"), null);
        var status = await older.StatusAsync(TestContext.Current.CancellationToken);
        Assert.False(status.HasDiscLookups);

        var building = new MusicIdClient(new HttpClient(new FakeServer(_ => Json("""
            { "version": "1.0.0.9", "ready": false, "data": { "refreshing": false, "build": { "stage": "musicbrainz", "message": "Building MusicBrainz's data.", "percent": 12.4 } }, "sources": [], "update": {} }
            """))), new Uri("http://127.0.0.1:7845"), null);
        status = await building.StatusAsync(TestContext.Current.CancellationToken);
        Assert.False(status.Ready);
        Assert.Null(status.Export);
        Assert.Equal("Building MusicBrainz's data.", status.Building);
    }

    [Fact]
    public async Task An_address_with_a_path_keeps_it_and_no_key_sends_none()
    {
        var server = new FakeServer(_ => Json(Ready));
        await new MusicIdClient(new HttpClient(server), new Uri("https://music.example.com/id"), null).StatusAsync(TestContext.Current.CancellationToken);
        Assert.Equal("https://music.example.com/id/v1/status", server.Asked[0].RequestUri!.ToString());
        Assert.False(server.Asked[0].Headers.Contains("X-Api-Key"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "{\"error\": \"an API key is needed\"}", "needs an API key")]
    [InlineData(HttpStatusCode.NotFound, "{\"error\": \"not found\"}", "is it a music-id server?")]
    [InlineData(HttpStatusCode.OK, "<html>a web page</html>", "not with JSON")]
    [InlineData(HttpStatusCode.OK, "{\"something\": \"else\"}", "not as music-id does")]
    [InlineData(HttpStatusCode.InternalServerError, "{\"error\": \"broken\"}", "500")]
    public async Task An_answer_that_isnt_music_ids_says_what_went_wrong(HttpStatusCode code, string body, string reason)
    {
        var client = new MusicIdClient(new HttpClient(new FakeServer(_ => Json(body, code))), new Uri("http://127.0.0.1:7845"), null);
        var exception = await Assert.ThrowsAsync<MusicIdException>(() => client.StatusAsync(TestContext.Current.CancellationToken));
        Assert.Contains(reason, exception.Message);
    }

    [Fact]
    public async Task Nothing_answering_says_so()
    {
        var client = new MusicIdClient(new HttpClient(new FakeServer(_ => throw new HttpRequestException("No connection could be made"))), new Uri("http://127.0.0.1:7845"), null);
        var exception = await Assert.ThrowsAsync<MusicIdException>(() => client.StatusAsync(TestContext.Current.CancellationToken));
        Assert.Contains("Nothing answered at http://127.0.0.1:7845/", exception.Message);
    }
}
