using System.Text.Json;
using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.Tagging;

/// <summary>One disc of a release: where it is in the release, what it is, and its tracks' lengths in milliseconds
/// (null where MusicBrainz doesn't have one).</summary>
public sealed record MediumChoice(int Position, int Count, string? Format, string? Title, IReadOnlyList<int?> Lengths);

/// <summary>
/// A release to pick by hand, for a disc music-id didn't know or that was tagged as the wrong pressing: what it is, to
/// tell it from the others, and each of its discs, to see which one is the disc in hand.
/// </summary>
public sealed class ReleaseChoice
{
    private ReleaseChoice(JsonElement release, double score, string by)
    {
        Release = release;
        Score = score;
        By = by;
        Mbid = Text(release, "mbid") ?? "";
        Title = Text(release, "title") ?? "Unknown album";
        Artist = release.TryGetProperty("artists", out var artists)
            ? string.Concat(artists.EnumerateArray().Select(a => (Text(a, "name") ?? "") + (Text(a, "join") ?? ""))).Trim() : "";
        Date = Text(release, "date");
        Country = Text(release, "country");
        Label = Text(release, "label");
        Catalog = Text(release, "catalog");
        Barcode = Text(release, "barcode");
        Status = Text(release, "status");
        var media = new List<MediumChoice>();
        if (release.TryGetProperty("media", out var list))
            foreach (var m in list.EnumerateArray())
            {
                var lengths = new List<int?>();
                if (m.TryGetProperty("track_list", out var tracks))
                    foreach (var t in tracks.EnumerateArray())
                        lengths.Add(t.TryGetProperty("length", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null);
                media.Add(new MediumChoice(m.TryGetProperty("position", out var p) ? p.GetInt32() : media.Count + 1,
                    m.TryGetProperty("count", out var c) ? c.GetInt32() : 0, Text(m, "format"), Text(m, "title"), lengths));
            }
        Media = media;
    }

    /// <summary>The release, as music-id gave it, with its whole track list.</summary>
    public JsonElement Release { get; }

    /// <summary>How well music-id thinks it fits: 1 for the disc's own ID; a search's score for a search.</summary>
    public double Score { get; }

    /// <summary>How music-id found it: <c>discid</c>, <c>toc</c> (the tracks' lengths), <c>text</c> (a search), or
    /// <c>mbid</c> (asked for by its MBID).</summary>
    public string By { get; }

    public string Mbid { get; }
    public string Title { get; }
    public string Artist { get; }
    public string? Date { get; }
    public string? Country { get; }
    public string? Label { get; }
    public string? Catalog { get; }
    public string? Barcode { get; }
    public string? Status { get; }
    public IReadOnlyList<MediumChoice> Media { get; }

    /// <summary>The tags for one disc of it, as the disc with that ID.</summary>
    public AlbumTags? Tags(int position, string? discId) => ReleaseTags.FromRelease(Release, discId, position);

    /// <summary>
    /// How far a disc of the release is from the disc in hand: null when it hasn't the same number of tracks (it can't be
    /// the disc), otherwise the tracks' mean difference in length, in seconds, over those MusicBrainz has a length for
    /// (0 when it has none).
    /// </summary>
    public static double? Distance(MediumChoice medium, DiscLayout layout)
    {
        var tracks = layout.AudioTracks.ToList();
        if (medium.Lengths.Count != tracks.Count) return null;
        var differences = new List<double>();
        for (var i = 0; i < tracks.Count; i++)
        {
            if (medium.Lengths[i] is not { } length) continue;
            var index = layout.Tracks.ToList().IndexOf(tracks[i]);
            var seconds = (layout.End(index) - tracks[i].Start) / (double)Cd.SectorsPerSecond;
            differences.Add(Math.Abs(seconds - length / 1000.0));
        }
        return differences.Count == 0 ? 0 : differences.Average();
    }

    /// <summary>The releases of a <c>/v1/disc</c> answer, or of a search by album (<c>/v1/search</c> with an album and
    /// no title), in music-id's order.</summary>
    public static List<ReleaseChoice> FromAnswer(JsonElement answer)
    {
        var choices = new List<ReleaseChoice>();
        if (!answer.TryGetProperty("results", out var results)) return choices;
        var seen = new HashSet<string>();
        foreach (var result in results.EnumerateArray())
        {
            var score = result.TryGetProperty("score", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetDouble() : 0;
            var by = Text(result, "by") ?? "";
            var releases = result.TryGetProperty("release", out var one) ? [one]
                : result.TryGetProperty("releases", out var many) ? many.EnumerateArray().ToList() : new List<JsonElement>();
            foreach (var release in releases)
            {
                // A disc ID on two discs of one release answers twice: the release is listed once, with both discs.
                var choice = new ReleaseChoice(release.Clone(), score, by);
                if (choice.Media.Count > 0 && seen.Add(choice.Mbid)) choices.Add(choice);
            }
        }
        return choices;
    }

    /// <summary>The release of a <c>/v1/release/{mbid}</c> answer.</summary>
    public static ReleaseChoice? FromRelease(JsonElement answer) =>
        answer.TryGetProperty("release", out var release) ? new ReleaseChoice(release.Clone(), 1, "mbid") : null;

    /// <summary>A release's MBID from what was pasted: the MBID itself, or a MusicBrainz address with one in it.</summary>
    public static string? MbidIn(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
        return match.Success ? match.Value.ToLowerInvariant() : null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
}
