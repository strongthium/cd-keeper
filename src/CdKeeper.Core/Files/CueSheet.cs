using System.Globalization;
using System.Text;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Files;

/// <summary>
/// A cue sheet for a disc kept as one file a track, so it can be burned back as it was: each track's file, its pregap
/// (index 0) as a time in the file before it, as EAC writes "gaps appended", its ISRC, pre-emphasis and copy flags,
/// and the disc's catalog number and CD-Text.
/// </summary>
public static class CueSheet
{
    public static string Write(AlbumTags album, DiscInfo disc, IReadOnlyList<string> files, IReadOnlyDictionary<(int Track, int Index), int> indexes,
        string? catalog, IReadOnlyDictionary<int, string> isrcs)
    {
        var text = new StringBuilder();
        if (album.Genres.Count > 0) text.Append("REM GENRE ").AppendLine(Quote(album.Genres[0]));
        if (album.Year is { } year) text.Append("REM DATE ").AppendLine(year);
        text.Append("REM DISCID ").AppendLine(disc.FreedbId.ToUpperInvariant());
        text.Append("REM MUSICBRAINZ_DISCID ").AppendLine(disc.DiscId);
        text.Append("REM COMMENT ").AppendLine(Quote("Strongthium CD Keeper " + Updater.RunningVersion.ToString(4)));
        if (catalog is not null) text.Append("CATALOG ").AppendLine(catalog);
        text.Append("PERFORMER ").AppendLine(Quote(album.Artist));
        text.Append("TITLE ").AppendLine(Quote(album.Title));

        var audio = disc.Layout.AudioTracks.ToList();
        for (var i = 0; i < audio.Count; i++)
        {
            var track = audio[i];
            var tags = album.Tracks.FirstOrDefault(t => t.Number == track.Number);
            // Index 0, if the track has a pregap, is in the file before: its time from that file's start.
            if (i > 0 && indexes.TryGetValue((track.Number, 0), out var pregap) && pregap < track.Start && pregap >= audio[i - 1].Start)
            {
                text.Append("  TRACK ").Append(track.Number.ToString("00", CultureInfo.InvariantCulture)).AppendLine(" AUDIO");
                Track(text, tags, track, isrcs);
                text.Append("    INDEX 00 ").AppendLine(Cd.Msf(pregap - audio[i - 1].Start));
                text.Append("FILE ").Append(Quote(files[i])).AppendLine(" WAVE");
                text.AppendLine("    INDEX 01 00:00:00");
                continue;
            }
            text.Append("FILE ").Append(Quote(files[i])).AppendLine(" WAVE");
            text.Append("  TRACK ").Append(track.Number.ToString("00", CultureInfo.InvariantCulture)).AppendLine(" AUDIO");
            Track(text, tags, track, isrcs);
            text.AppendLine("    INDEX 01 00:00:00");
        }
        return text.ToString();
    }

    private static void Track(StringBuilder text, TrackTags? tags, TrackEntry track, IReadOnlyDictionary<int, string> isrcs)
    {
        if (tags is not null)
        {
            text.Append("    TITLE ").AppendLine(Quote(tags.Title));
            text.Append("    PERFORMER ").AppendLine(Quote(tags.Artist));
        }
        if ((isrcs.GetValueOrDefault(track.Number) ?? tags?.Isrc) is { } isrc) text.Append("    ISRC ").AppendLine(isrc);
        var flags = new List<string>();
        if (track.CopyPermitted) flags.Add("DCP");
        if (track.PreEmphasis) flags.Add("PRE");
        if (flags.Count > 0) text.Append("    FLAGS ").AppendLine(string.Join(' ', flags));
    }

    private static string Quote(string text) => "\"" + text.Replace("\"", "'") + "\"";
}
