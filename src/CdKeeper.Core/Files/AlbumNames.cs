using System.Globalization;
using System.Text;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Files;

/// <summary>
/// Where an album goes and what its files are called, from the settings' patterns: {album artist}, {album}, {year},
/// {disc}, {track}, {title} and {artist}. Each disc of an album of more than one goes in a folder of its own in the album's
/// ("Disk 2"); without those folders, they go in the album's together, and their files are numbered with the disc first
/// ("2-03 Title"). Names are made safe for Windows.
/// </summary>
public static class AlbumNames
{
    private const int MostPerName = 120;

    /// <summary>Where a disc's files go: the album's folder, or the disc's own in it.</summary>
    public static string Folder(Settings settings, AlbumTags album) =>
        DiscFolder(settings, album.DiscNumber, album.DiscTotal) is { } disc ? Path.Combine(AlbumFolder(settings, album), disc) : AlbumFolder(settings, album);

    /// <summary>A disc's own folder's name; null when it has none: the album's only disc, or no such folders wanted.</summary>
    public static string? DiscFolder(Settings settings, int disc, int discs)
    {
        const string Disc = "{disc}";
        if (discs < 2 || !settings.DiscFolderPattern.Contains(Disc, StringComparison.OrdinalIgnoreCase) || settings.FolderPattern.Contains(Disc, StringComparison.OrdinalIgnoreCase)) return null;
        return Safe(settings.DiscFolderPattern.Replace(Disc, disc.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The album's folder, that every disc of it is in.</summary>
    public static string AlbumFolder(Settings settings, AlbumTags album)
    {
        var parts = Fill(settings.FolderPattern, album, null).Split('\\', '/').Select(Safe).Where(p => p.Length > 0).ToList();
        if (parts.Count == 0) parts.Add(Safe(album.Title));
        return Path.Combine([settings.MusicFolder, .. parts]);
    }

    public static string FileName(Settings settings, AlbumTags album, TrackTags track) =>
        Safe(Fill(album.DiscTotal > 1 && DiscFolder(settings, album.DiscNumber, album.DiscTotal) is null ? settings.DiscFilePattern : settings.FilePattern, album, track)) is { Length: > 0 } name ? name : $"{track.Number:00}";

    /// <summary>The cue sheet's and log's name: the album's, and its disc's when it has more than one.</summary>
    public static string DiscName(AlbumTags album) =>
        Safe(album.DiscTotal > 1 ? $"{album.Title} (disc {album.DiscNumber})" : album.Title) is { Length: > 0 } name ? name : "Disc";

    private static string Fill(string pattern, AlbumTags album, TrackTags? track)
    {
        var text = new StringBuilder();
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] != '{')
            {
                text.Append(pattern[i]);
                continue;
            }
            var close = pattern.IndexOf('}', i);
            if (close < 0)
            {
                text.Append(pattern[i..]);
                break;
            }
            var field = pattern[(i + 1)..close].Trim().ToLowerInvariant();
            // A value is put in with slashes made harmless, so "AC/DC" can't become two folders.
            var value = field switch
            {
                "album artist" or "albumartist" => album.Artist,
                "album" => album.Title,
                "year" => album.Year ?? "",
                "disc" => album.DiscNumber.ToString(CultureInfo.InvariantCulture),
                "track" => track is null ? "" : track.Number.ToString("00", CultureInfo.InvariantCulture),
                "title" => track?.Title ?? "",
                "artist" => track?.Artist ?? album.Artist,
                _ => pattern[i..(close + 1)],
            };
            text.Append(value.Replace('/', '-').Replace('\\', '-'));
            i = close;
        }
        // An empty value leaves its brackets: "Album ()" becomes "Album".
        return text.ToString().Replace("()", "").Replace("[]", "").Replace("  ", " ").Trim();
    }

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>A name Windows takes: its forbidden characters replaced (": " with " - ", a colon with a dash, a double
    /// quote with a single one, the rest with an
    /// underscore), no dots or spaces at its end, not a device's name, and not too long.</summary>
    public static string Safe(string name)
    {
        name = name.Replace(": ", " - ");
        var text = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            text.Append(c switch
            {
                ':' => '-',
                '"' => '\'',
                '<' or '>' or '|' or '?' or '*' or '/' or '\\' => '_',
                < ' ' => ' ',
                _ => c,
            });
        }
        var safe = text.ToString().Trim();
        if (safe.Length > MostPerName) safe = safe[..MostPerName].Trim();
        safe = safe.TrimEnd('.', ' ');
        var stem = safe.Split('.')[0];
        if (Reserved.Contains(stem)) safe = "_" + safe;
        return safe;
    }
}
