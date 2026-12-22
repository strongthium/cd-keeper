using System.Net;
using System.Text.Json;

namespace Strongthium.CdKeeper;

/// <summary>What a music-id server says about itself (<c>GET /v1/status</c>).</summary>
/// <param name="DiscIds">How many disc IDs it can look up: null for a music-id older than its disc lookups.</param>
/// <param name="Building">What it's building, while it isn't ready.</param>
public sealed record MusicIdStatus(string Version, bool Ready, string? Export, long? DiscIds, string? Building)
{
    public bool HasDiscLookups => DiscIds is not null;
}

/// <summary>A music-id server's answer that isn't one: unreachable, the wrong key, or not music-id.</summary>
public sealed class MusicIdException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Asks the owner's music-id server, at the address in the settings, sending its key when there is one. This is the only
/// place CD Keeper gets MusicBrainz's and AcoustID's data from.
/// </summary>
public sealed class MusicIdClient(HttpClient http, Uri address, string? key)
{
    private static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(10);

    public Uri Address { get; } = address;

    public async Task<MusicIdStatus> StatusAsync(CancellationToken cancel = default)
    {
        using var json = await GetAsync("v1/status", cancel);
        var root = json.RootElement;
        try
        {
            var data = root.GetProperty("data");
            string? export = null;
            long? discIds = null;
            if (data.TryGetProperty("musicbrainz", out var musicBrainz))
            {
                export = musicBrainz.TryGetProperty("export", out var e) ? e.GetString() : null;
                if (musicBrainz.TryGetProperty("disc_ids", out var d) && d.ValueKind == JsonValueKind.Number) discIds = d.GetInt64();
            }
            var building = data.TryGetProperty("build", out var build) && build.TryGetProperty("message", out var message) ? message.GetString() : null;
            return new MusicIdStatus(root.GetProperty("version").GetString() ?? "", root.GetProperty("ready").GetBoolean(), export, discIds, building);
        }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException)
        {
            throw new MusicIdException($"{Address} answered, but not as music-id does: is it a music-id server?", exception);
        }
    }

    /// <summary>
    /// The releases a disc is, from its table of contents (MusicBrainz's form, as <see cref="Drives.DiscIds.MusicBrainzToc"/>
    /// gives it), best first: by its disc ID, or by its tracks' lengths when MusicBrainz doesn't have the ID. None is an
    /// answer too. A music-id older than its disc lookups answers 404, which is said as such.
    /// </summary>
    public async Task<List<Tagging.DiscMatch>> DiscAsync(int[] toc, string discId, CancellationToken cancel = default)
    {
        var body = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { ["toc"] = toc, ["limit"] = 25 }, DiscJson.Default.DictionaryStringObject);
        using var json = await SendAsync(HttpMethod.Post, "v1/disc", body, cancel, olderIf404: true);
        return Tagging.ReleaseTags.FromDiscAnswer(json!.RootElement, discId);
    }

    /// <summary>The releases a disc may be, as in <see cref="DiscAsync"/>, to pick from by hand.</summary>
    public async Task<List<Tagging.ReleaseChoice>> DiscChoicesAsync(int[] toc, CancellationToken cancel = default)
    {
        var body = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { ["toc"] = toc, ["limit"] = 25 }, DiscJson.Default.DictionaryStringObject);
        using var json = await SendAsync(HttpMethod.Post, "v1/disc", body, cancel, olderIf404: true);
        return Tagging.ReleaseChoice.FromAnswer(json!.RootElement);
    }

    /// <summary>Releases by their album's name, and its artist when it's given: music-id's search by album.</summary>
    public async Task<List<Tagging.ReleaseChoice>> SearchAlbumAsync(string? artist, string album, CancellationToken cancel = default)
    {
        var request = new Dictionary<string, object> { ["album"] = album, ["limit"] = 25, ["genres"] = false };
        if (!string.IsNullOrWhiteSpace(artist)) request["artist"] = artist;
        using var json = await SendAsync(HttpMethod.Post, "v1/search", System.Text.Json.JsonSerializer.Serialize(request, DiscJson.Default.DictionaryStringObject), cancel);
        return Tagging.ReleaseChoice.FromAnswer(json!.RootElement);
    }

    /// <summary>
    /// Releases by whatever was typed in one box: an album's name, with or without its artist, in either order. music-id
    /// wants to know which words are which, so when the whole of it isn't an album's name, each way to part it is asked,
    /// until one finds something.
    /// </summary>
    public async Task<List<Tagging.ReleaseChoice>> FindAsync(string text, CancellationToken cancel = default)
    {
        foreach (var (artist, album) in Ways(text))
            if (await SearchAlbumAsync(artist, album, cancel) is { Count: > 0 } found) return found;
        return [];
    }

    /// <summary>The ways to part a search into an artist and an album, the likeliest first.</summary>
    internal static List<(string? Artist, string Album)> Ways(string text)
    {
        var words = text.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var whole = string.Join(' ', words);
        var ways = new List<(string?, string)>();
        if (whole.Length == 0) return ways;
        ways.Add((null, whole));
        foreach (var mark in new[] { " - ", " – ", " / ", ", " })
            if (whole.IndexOf(mark, StringComparison.Ordinal) is > 0 and var at && whole[(at + mark.Length)..].Trim() is { Length: > 0 } after)
            {
                ways.Add((whole[..at].Trim(), after));
                ways.Add((after, whole[..at].Trim()));
            }
        if (whole.LastIndexOf(" by ", StringComparison.OrdinalIgnoreCase) is > 0 and var by) ways.Add((whole[(by + 4)..], whole[..by]));
        // An artist's name is most often two words, at either end.
        if (words.Length <= 10)
            foreach (var count in Enumerable.Range(1, Math.Max(0, words.Length - 1)).OrderBy(c => Math.Abs(c - 2)).ThenBy(c => c))
            {
                ways.Add((string.Join(' ', words[^count..]), string.Join(' ', words[..^count])));
                ways.Add((string.Join(' ', words[..count]), string.Join(' ', words[count..])));
            }
        return [.. ways.Distinct()];
    }

    /// <summary>A release by its MBID, with its whole track list; null when music-id hasn't one by that MBID.</summary>
    public async Task<Tagging.ReleaseChoice?> ReleaseAsync(string mbid, CancellationToken cancel = default)
    {
        using var json = await SendAsync(HttpMethod.Get, "v1/release/" + Uri.EscapeDataString(mbid), null, cancel, missingIf404: true);
        return json is null ? null : Tagging.ReleaseChoice.FromRelease(json.RootElement);
    }

    private async Task<JsonDocument> GetAsync(string path, CancellationToken cancel) => (await SendAsync(HttpMethod.Get, path, null, cancel))!;

    private async Task<JsonDocument?> SendAsync(HttpMethod method, string path, string? body, CancellationToken cancel, bool olderIf404 = false, bool missingIf404 = false)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(AskTimeout);
        // An address with a path of its own (behind a web server, say) keeps it: v1/... goes after it.
        var root = Address.AbsoluteUri.EndsWith('/') ? Address : new Uri(Address.AbsoluteUri + "/");
        using var request = new HttpRequestMessage(method, new Uri(root, path));
        if (body is not null) request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        if (!string.IsNullOrEmpty(key)) request.Headers.Add("X-Api-Key", key);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, timeout.Token);
        }
        catch (HttpRequestException exception)
        {
            throw new MusicIdException($"Nothing answered at {Address}: is music-id running there? ({exception.Message})", exception);
        }
        catch (OperationCanceledException exception) when (!cancel.IsCancellationRequested)
        {
            throw new MusicIdException($"{Address} didn't answer within {AskTimeout.TotalSeconds:0} seconds.", exception);
        }
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new MusicIdException(string.IsNullOrEmpty(key) ? "The server needs an API key: put its key in the settings." : "The server didn't take the API key: check it in the settings.");
            if (response.StatusCode == HttpStatusCode.NotFound && missingIf404) return null;
            if (response.StatusCode == HttpStatusCode.NotFound && olderIf404)
                throw new MusicIdException($"{Address} doesn't look up discs: it's a music-id older than its disc lookups, or not music-id. Update it.");
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new MusicIdException($"{Address} answered {path} with 404: is it a music-id server?");
            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.ServiceUnavailable)
                throw new MusicIdException($"The server answered {(int)response.StatusCode} {response.ReasonPhrase}.");
            try
            {
                return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
            }
            catch (JsonException exception)
            {
                throw new MusicIdException($"{Address} answered, but not with JSON: is it a music-id server?", exception);
            }
        }
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, object>))]
[System.Text.Json.Serialization.JsonSerializable(typeof(int[]))]
[System.Text.Json.Serialization.JsonSerializable(typeof(int))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
[System.Text.Json.Serialization.JsonSerializable(typeof(bool))]
internal sealed partial class DiscJson : System.Text.Json.Serialization.JsonSerializerContext;
