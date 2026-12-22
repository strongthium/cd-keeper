using System.Text.Json;
using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.Tagging;

/// <summary>A release music-id says a disc may be: how sure (1 for its disc ID), how it was found, and its tags for that
/// disc.</summary>
public sealed record DiscMatch(double Score, string By, AlbumTags Album);

/// <summary>Turns music-id's answers into tags: a release from <c>/v1/disc</c>, with its whole track list and the disc of
/// it this is; or, for a disc music-id doesn't know, the disc's own CD-Text, or nothing but numbers.</summary>
public static class ReleaseTags
{
    /// <summary>The releases of a <c>/v1/disc</c> answer, best first.</summary>
    public static List<DiscMatch> FromDiscAnswer(JsonElement answer, string discId)
    {
        var matches = new List<DiscMatch>();
        if (!answer.TryGetProperty("results", out var results)) return matches;
        foreach (var result in results.EnumerateArray())
        {
            if (!result.TryGetProperty("release", out var release)) continue;
            var album = FromRelease(release, discId);
            if (album is null) continue;
            matches.Add(new DiscMatch(result.TryGetProperty("score", out var s) ? s.GetDouble() : 0, Text(result, "by") ?? "", album));
        }
        return matches;
    }

    /// <summary>A release's tags for the disc of it in <c>medium</c>, or the one at <paramref name="position"/>; null when the
    /// answer doesn't have that disc's tracks.</summary>
    public static AlbumTags? FromRelease(JsonElement release, string? discId = null, int? position = null)
    {
        position ??= release.TryGetProperty("medium", out var medium) && medium.TryGetProperty("position", out var p) ? p.GetInt32() : 1;
        if (!release.TryGetProperty("media", out var media)) return null;
        JsonElement? disc = null;
        var discs = 0;
        foreach (var m in media.EnumerateArray())
        {
            discs++;
            if (m.TryGetProperty("position", out var mp) && mp.GetInt32() == position) disc = m;
        }
        if (disc is not { } thisDisc || !thisDisc.TryGetProperty("track_list", out var trackList)) return null;

        var tracks = new List<TrackTags>();
        foreach (var t in trackList.EnumerateArray())
        {
            var recording = t.TryGetProperty("recording", out var r) ? r : default;
            var artists = Artists(t);
            if (artists.Count == 0 && recording.ValueKind == JsonValueKind.Object) artists = Artists(recording);
            tracks.Add(new TrackTags(
                t.TryGetProperty("position", out var tp) ? tp.GetInt32() : tracks.Count + 1,
                Text(t, "title") ?? (recording.ValueKind == JsonValueKind.Object ? Text(recording, "title") : null) ?? $"Track {tracks.Count + 1}",
                artists,
                recording.ValueKind == JsonValueKind.Object && recording.TryGetProperty("isrcs", out var isrcs) && isrcs.GetArrayLength() > 0 ? isrcs[0].GetString() : null,
                recording.ValueKind == JsonValueKind.Object ? Text(recording, "mbid") : null,
                Text(t, "mbid"),
                recording.ValueKind == JsonValueKind.Object ? Genres(recording) : [])
            {
                Length = t.TryGetProperty("length", out var length) && length.ValueKind == JsonValueKind.Number ? length.GetInt32() : null,
                Isrcs = recording.ValueKind == JsonValueKind.Object && recording.TryGetProperty("isrcs", out var codes) ? [.. codes.EnumerateArray().Select(c => c.GetString()).OfType<string>()] : [],
                Performers = Artists(recording) is { Count: > 0 } performers && !performers.Select(p => (p.Mbid, p.Name)).SequenceEqual(artists.Select(a => (a.Mbid, a.Name))) ? performers : [],
            });
        }

        var group = release.TryGetProperty("group", out var g) ? g : default;
        var cover = release.TryGetProperty("cover", out var c) ? c : default;
        var sizes = new Dictionary<int, string>();
        string? coverUrl = null;
        if (cover.ValueKind == JsonValueKind.Object)
        {
            var hasFront = !cover.TryGetProperty("front", out var front) || front.ValueKind != JsonValueKind.False;
            if (hasFront)
            {
                coverUrl = Text(cover, "url");
                if (cover.TryGetProperty("thumbnails", out var thumbnails))
                    foreach (var size in new[] { 250, 500, 1200 })
                        if (Text(thumbnails, size.ToString(System.Globalization.CultureInfo.InvariantCulture)) is { } url) sizes[size] = url;
            }
            else if (Text(cover, "group_url") is { } groupCover)
            {
                // The album's cover, from another release of it: the Archive has the same smaller sizes of it.
                coverUrl = groupCover;
                if (groupCover.EndsWith("/front", StringComparison.Ordinal))
                    foreach (var size in new[] { 250, 500, 1200 }) sizes[size] = $"{groupCover}-{size}";
            }
        }
        return new AlbumTags
        {
            Title = Text(release, "title") ?? "Unknown album",
            Artists = Artists(release),
            Tracks = tracks,
            DiscNumber = position.Value,
            DiscTotal = Math.Max(discs, release.TryGetProperty("medium", out var m2) && m2.TryGetProperty("count", out var mc) ? mc.GetInt32() : 1),
            DiscSubtitle = Text(thisDisc, "title"),
            Date = Text(release, "date"),
            OriginalDate = group.ValueKind == JsonValueKind.Object ? Text(group, "first") : null,
            Country = Text(release, "country"),
            Status = Text(release, "status"),
            PrimaryType = group.ValueKind == JsonValueKind.Object ? Text(group, "type") : null,
            SecondaryTypes = group.ValueKind == JsonValueKind.Object && group.TryGetProperty("secondary", out var secondary)
                ? [.. secondary.EnumerateArray().Select(e => e.GetString()!).Where(e => e is not null)] : [],
            Label = Text(release, "label"),
            Catalog = Text(release, "catalog"),
            Barcode = Text(release, "barcode"),
            Language = Text(release, "language"),
            Script = Text(release, "script"),
            Media = Text(thisDisc, "format"),
            ReleaseMbid = Text(release, "mbid"),
            GroupMbid = group.ValueKind == JsonValueKind.Object ? Text(group, "mbid") : null,
            DiscId = discId,
            Genres = Genres(release),
            CoverUrl = coverUrl,
            CoverSizes = sizes,
            Identified = true,
        };
    }

    /// <summary>Tags for a disc music-id doesn't know: its CD-Text where it has some, and "Unknown" where not, so it's kept
    /// and can be tagged later.</summary>
    public static AlbumTags Unknown(DiscInfo disc)
    {
        var text = disc.CdText;
        var albumArtist = text?.AlbumArtist ?? "Unknown artist";
        var tracks = disc.Layout.AudioTracks.Select(t => new TrackTags(
            t.Number,
            text?.Titles.GetValueOrDefault(t.Number) ?? $"Track {t.Number}",
            [new Credit(text?.Artists.GetValueOrDefault(t.Number) ?? albumArtist)],
            disc.Isrcs.GetValueOrDefault(t.Number) ?? text?.Isrcs.GetValueOrDefault(t.Number))).ToList();
        return new AlbumTags
        {
            Title = text?.Album ?? $"Unknown album {disc.DiscId[..8]}",
            Artists = [new Credit(albumArtist)],
            Tracks = tracks,
            Barcode = disc.Catalog ?? text?.Catalog,
            Genres = text?.Genre is { } genre ? [genre] : [],
            DiscId = disc.DiscId,
            Media = "CD",
            Identified = false,
        };
    }

    /// <summary>Tags typed by hand: the album, its artist and year, and each track's title, and artist where it isn't the
    /// album's (a compilation's). A blank title is "Track n".</summary>
    public static AlbumTags Typed(DiscInfo disc, string album, string artist, string? year, IReadOnlyList<(string Title, string? Artist)> titles,
        int discNumber = 1, int discTotal = 1)
    {
        var albumArtist = artist.Trim() is { Length: > 0 } a ? a : "Unknown artist";
        var tracks = disc.Layout.AudioTracks.Select((t, i) =>
        {
            var (title, trackArtist) = i < titles.Count ? titles[i] : ("", null);
            return new TrackTags(
                t.Number,
                title.Trim() is { Length: > 0 } named ? named : $"Track {t.Number}",
                [new Credit(trackArtist?.Trim() is { Length: > 0 } own ? own : albumArtist)],
                disc.Isrcs.GetValueOrDefault(t.Number));
        }).ToList();
        return new AlbumTags
        {
            Title = album.Trim() is { Length: > 0 } title ? title : $"Unknown album {disc.DiscId[..8]}",
            Artists = [new Credit(albumArtist)],
            Tracks = tracks,
            DiscNumber = Math.Max(1, discNumber),
            DiscTotal = Math.Max(Math.Max(1, discNumber), discTotal),
            Date = year?.Trim() is { Length: 4 } y && y.All(char.IsAsciiDigit) ? y : null,
            Barcode = disc.Catalog,
            DiscId = disc.DiscId,
            Media = "CD",
            Identified = true,
        };
    }

    /// <summary>A release with what was typed over it: the names, year and disc as typed, and everything else that's published
    /// of it kept.</summary>
    public static AlbumTags Edited(AlbumTags release, AlbumTags typed)
    {
        static IReadOnlyList<Credit> Same(IReadOnlyList<Credit> published, IReadOnlyList<Credit> said) => Credits.Text(published) == Credits.Text(said) ? published : said;
        return release with
        {
            Title = typed.Title,
            Artists = Same(release.Artists, typed.Artists),
            Date = typed.Date is null || release.Date?.StartsWith(typed.Date, StringComparison.Ordinal) == true ? release.Date : typed.Date,
            DiscNumber = typed.DiscNumber,
            DiscTotal = typed.DiscTotal,
            DiscId = typed.DiscId,
            Tracks = [.. typed.Tracks.Select(t => release.Tracks.FirstOrDefault(r => r.Number == t.Number) is { } track
                ? track with { Title = t.Title, Artists = Same(track.Artists, t.Artists) } : t)],
        };
    }

    private static List<Credit> Artists(JsonElement element)
    {
        var credits = new List<Credit>();
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("artists", out var artists)) return credits;
        foreach (var a in artists.EnumerateArray())
            credits.Add(new Credit(Text(a, "name") ?? "", Text(a, "join") ?? "", Text(a, "sort_name"), Text(a, "mbid")));
        return credits;
    }

    private static List<string> Genres(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty("genres", out var genres)
            ? [.. genres.EnumerateArray().Select(g => Text(g, "name")).Where(n => n is not null).Select(n => n!)] : [];

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
}
