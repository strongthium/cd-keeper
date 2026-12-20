using System.Security.Cryptography;
using System.Text;

namespace Strongthium.CdKeeper.Drives;

/// <summary>
/// The IDs a disc is known by, worked out from its table of contents. MusicBrainz's leaves out the data track at the
/// end of an Enhanced CD (its audio ends 11,400 sectors before that track) but keeps a data track at the start; it
/// counts sectors from the start of the lead-in, so 150 more than the drive does.
/// </summary>
public static class DiscIds
{
    /// <summary>The table of contents as MusicBrainz and music-id's <c>POST /v1/disc</c> take it: the first and last
    /// track, the lead-out, then each track's start.</summary>
    public static int[] MusicBrainzToc(DiscLayout layout)
    {
        var tracks = Counted(layout, out var leadOut);
        return [tracks[0].Number, tracks[^1].Number, leadOut + Cd.LeadIn, .. tracks.Select(t => t.Start + Cd.LeadIn)];
    }

    /// <summary>The MusicBrainz disc ID: the SHA-1 of the table of contents in hex (two digits each for the first and
    /// last track, eight each for the lead-out and 99 track starts, 0 for tracks that aren't there), in base64 with
    /// '.', '_' and '-' for '+', '/' and '='.</summary>
    public static string MusicBrainz(DiscLayout layout)
    {
        var toc = MusicBrainzToc(layout);
        var text = new StringBuilder(2 + 2 + 8 * 100);
        text.Append(toc[0].ToString("X2")).Append(toc[1].ToString("X2")).Append(toc[2].ToString("X8"));
        for (var track = 1; track <= 99; track++)
        {
            var at = track - toc[0];
            text.Append((at >= 0 && at < toc.Length - 3 ? toc[3 + at] : 0).ToString("X8"));
        }
        return Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(text.ToString()))).Replace('+', '.').Replace('/', '_').Replace('=', '-');
    }

    /// <summary>The freedb (CDDB) ID, of every track, data ones too: the digits of each track's start in seconds added
    /// up, the disc's length in seconds, and how many tracks it has, as eight hex digits.</summary>
    public static string Freedb(DiscLayout layout)
    {
        var sum = 0;
        foreach (var track in layout.Tracks)
            for (var seconds = (track.Start + Cd.LeadIn) / Cd.SectorsPerSecond; seconds > 0; seconds /= 10) sum += seconds % 10;
        var length = (layout.LeadOut + Cd.LeadIn) / Cd.SectorsPerSecond - (layout.Tracks[0].Start + Cd.LeadIn) / Cd.SectorsPerSecond;
        return ((uint)(sum % 0xFF) << 24 | (uint)length << 8 | (uint)layout.Tracks.Count).ToString("x8");
    }

    /// <summary>The tracks a disc ID counts, and where their audio ends: all but the data tracks after the last audio one.</summary>
    private static List<TrackEntry> Counted(DiscLayout layout, out int leadOut)
    {
        var last = -1;
        for (var i = 0; i < layout.Tracks.Count; i++)
            if (layout.Tracks[i].Audio) last = i;
        if (last < 0) throw new ArgumentException("The disc has no audio tracks.", nameof(layout));
        leadOut = layout.End(last);
        return [.. layout.Tracks.Take(last + 1)];
    }
}

/// <summary>Everything a disc says about itself: its table of contents, the IDs worked out from it, and its CD-Text,
/// catalog number (barcode) and tracks' ISRCs, when it has them.</summary>
public sealed record DiscInfo(DiscLayout Layout, CdTextInfo? CdText, string? Catalog, IReadOnlyDictionary<int, string> Isrcs)
{
    public string DiscId { get; } = DiscIds.MusicBrainz(Layout);
    public int[] MusicBrainzToc { get; } = DiscIds.MusicBrainzToc(Layout);
    public string FreedbId { get; } = DiscIds.Freedb(Layout);

    /// <summary>The disc's length, in seconds, as a person reads it: its audio's.</summary>
    public int Seconds => Layout.AudioEnd / Cd.SectorsPerSecond;
}
