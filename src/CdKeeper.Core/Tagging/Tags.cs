namespace Strongthium.CdKeeper.Tagging;

/// <summary>An artist as credited: the name on the release, the artist's own sort name and MBID, and what joins it to
/// the next ("feat.", " &amp; ").</summary>
public sealed record Credit(string Name, string Join = "", string? SortName = null, string? Mbid = null);

/// <summary>One track's tags.</summary>
public sealed record TrackTags(
    int Number,
    string Title,
    IReadOnlyList<Credit> Artists,
    string? Isrc = null,
    string? RecordingMbid = null,
    string? TrackMbid = null,
    IReadOnlyList<string>? Genres = null)
{
    public string Artist => Credits.Text(Artists);

    /// <summary>How long it is, in milliseconds, as MusicBrainz has it.</summary>
    public int? Length { get; init; }

    /// <summary>Every ISRC MusicBrainz has for its recording.</summary>
    public IReadOnlyList<string> Isrcs { get; init; } = [];

    /// <summary>Who plays on the recording, where the release credits someone else: on a classical album the track is its
    /// composer's, and the recording its orchestra's and conductor's.</summary>
    public IReadOnlyList<Credit> Performers { get; init; } = [];
}

/// <summary>
/// What a disc is: its album's tags and its own tracks'. From music-id, or, for a disc it doesn't know, from the disc's
/// CD-Text, or made up ("Unknown artist") until someone tags it.
/// </summary>
public sealed record AlbumTags
{
    public required string Title { get; init; }
    public required IReadOnlyList<Credit> Artists { get; init; }
    public required IReadOnlyList<TrackTags> Tracks { get; init; }
    public int DiscNumber { get; init; } = 1;
    public int DiscTotal { get; init; } = 1;
    public string? DiscSubtitle { get; init; }
    public string? Date { get; init; }
    public string? OriginalDate { get; init; }
    public string? Country { get; init; }
    public string? Status { get; init; }
    public string? PrimaryType { get; init; }
    public IReadOnlyList<string> SecondaryTypes { get; init; } = [];
    public string? Label { get; init; }
    public string? Catalog { get; init; }
    public string? Barcode { get; init; }
    public string? Language { get; init; }
    public string? Script { get; init; }
    public string? Media { get; init; }
    public string? ReleaseMbid { get; init; }
    public string? GroupMbid { get; init; }
    public string? DiscId { get; init; }
    public IReadOnlyList<string> Genres { get; init; } = [];
    /// <summary>The front cover's address, and its smaller sizes by width (250, 500, 1200), when there's one.</summary>
    public string? CoverUrl { get; init; }
    public IReadOnlyDictionary<int, string> CoverSizes { get; init; } = new Dictionary<int, string>();
    /// <summary>Whether these came from music-id; otherwise the disc waits in "Needs tags".</summary>
    public bool Identified { get; init; }

    public string Artist => Credits.Text(Artists);

    /// <summary>A compilation: Various Artists, or a release group MusicBrainz says is one.</summary>
    public bool Compilation => SecondaryTypes.Contains("compilation") || Artists.Any(a => a.Mbid == Credits.VariousArtists);

    /// <summary>The release in a line, to tell it from the others: when and where it came out, on what label, its catalog
    /// number, its barcode and what it is.</summary>
    public string Published => string.Join(" · ", new[]
    {
        Date, Country, string.Join(" ", new[] { Label, Catalog }.OfType<string>()), Barcode is null ? null : $"barcode {Barcode}", Media,
        OriginalDate is { Length: >= 4 } first && Date?.StartsWith(first[..4], StringComparison.Ordinal) != true ? $"first out {first[..4]}" : null,
    }.Where(p => p is { Length: > 0 }));

    public string? Year => Date is { Length: >= 4 } d ? d[..4] : null;
}

public static class Credits
{
    /// <summary>MusicBrainz's Various Artists.</summary>
    public const string VariousArtists = "89ad4ac3-39f7-470e-963a-56509c546377";

    /// <summary>A credit as it's written: each name and what joins it to the next.</summary>
    public static string Text(IReadOnlyList<Credit> credits) => string.Concat(credits.Select(c => c.Name + c.Join)).Trim();

    /// <summary>The sort form, as MusicBrainz gives each artist's: "Band, The & Singer, Bea".</summary>
    public static string? Sort(IReadOnlyList<Credit> credits) =>
        credits.All(c => c.SortName is null) ? null : string.Concat(credits.Select(c => (c.SortName ?? c.Name) + c.Join)).Trim();
}

/// <summary>
/// The Vorbis comments a track's file gets, named as MusicBrainz Picard names them, so every player and tagger reads
/// them; a tag with several values (two artists) is written once for each.
/// </summary>
public static class VorbisTags
{
    public static List<(string Name, string Value)> For(AlbumTags album, TrackTags track, IEnumerable<(string Name, string Value)>? extra = null)
    {
        var tags = new List<(string, string)>
        {
            ("TITLE", track.Title),
            ("ARTIST", track.Artist),
        };
        tags.AddRange(track.Artists.Select(a => ("ARTISTS", a.Name)));
        Add(tags, "ARTISTSORT", Credits.Sort(track.Artists));
        tags.Add(("ALBUM", album.Title));
        tags.Add(("ALBUMARTIST", album.Artist));
        Add(tags, "ALBUMARTISTSORT", Credits.Sort(album.Artists));
        tags.Add(("TRACKNUMBER", track.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        tags.Add(("TRACKTOTAL", album.Tracks.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        tags.Add(("DISCNUMBER", album.DiscNumber.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        tags.Add(("DISCTOTAL", album.DiscTotal.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Add(tags, "DISCSUBTITLE", album.DiscSubtitle);
        Add(tags, "DATE", album.Date);
        Add(tags, "ORIGINALDATE", album.OriginalDate);
        Add(tags, "ORIGINALYEAR", album.OriginalDate is { Length: >= 4 } original ? original[..4] : null);
        foreach (var genre in (track.Genres is { Count: > 0 } own ? own : album.Genres).Take(3)) tags.Add(("GENRE", genre));
        Add(tags, "LABEL", album.Label);
        Add(tags, "CATALOGNUMBER", album.Catalog);
        Add(tags, "BARCODE", album.Barcode);
        tags.AddRange(track.Isrcs.Prepend(track.Isrc).OfType<string>().Distinct().Select(i => ("ISRC", i)));
        tags.AddRange(track.Performers.Select(p => ("PERFORMER", p.Name)));
        Add(tags, "RELEASECOUNTRY", album.Country);
        Add(tags, "RELEASESTATUS", album.Status);
        if (album.PrimaryType is { } type) tags.Add(("RELEASETYPE", type));
        tags.AddRange(album.SecondaryTypes.Select(t => ("RELEASETYPE", t)));
        Add(tags, "MEDIA", album.Media);
        Add(tags, "LANGUAGE", album.Language);
        Add(tags, "SCRIPT", album.Script);
        if (album.Compilation) tags.Add(("COMPILATION", "1"));
        // Picard's names: MUSICBRAINZ_TRACKID is the recording's MBID; the track's own is the release track's.
        Add(tags, "MUSICBRAINZ_TRACKID", track.RecordingMbid);
        Add(tags, "MUSICBRAINZ_RELEASETRACKID", track.TrackMbid);
        Add(tags, "MUSICBRAINZ_ALBUMID", album.ReleaseMbid);
        Add(tags, "MUSICBRAINZ_RELEASEGROUPID", album.GroupMbid);
        tags.AddRange(track.Artists.Where(a => a.Mbid is not null).Select(a => ("MUSICBRAINZ_ARTISTID", a.Mbid!)));
        tags.AddRange(album.Artists.Where(a => a.Mbid is not null).Select(a => ("MUSICBRAINZ_ALBUMARTISTID", a.Mbid!)));
        Add(tags, "MUSICBRAINZ_DISCID", album.DiscId);
        if (extra is not null) tags.AddRange(extra);
        return tags;
    }

    private static void Add(List<(string, string)> tags, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) tags.Add((name, value));
    }
}
