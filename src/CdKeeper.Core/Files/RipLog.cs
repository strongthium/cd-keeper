using System.Globalization;
using System.Text;
using Strongthium.CdKeeper.Checking;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Reading;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Files;

/// <summary>
/// A disc's log, beside its files: the drive and how it read, each track's CRCs and what CTDB said about them, the
/// sectors read again, and anything not verified. Plain text, to be read by a person, or kept as proof of the copy.
/// </summary>
public static class RipLog
{
    public static string Write(ICdDrive drive, DiscRip rip, AlbumTags album, Verification? verification, IReadOnlyList<string> files, DateTimeOffset when)
    {
        var text = new StringBuilder();
        var c = CultureInfo.InvariantCulture;
        text.AppendLine(c, $"Strongthium CD Keeper {Updater.RunningVersion.ToString(4)}, {when:yyyy-MM-dd HH:mm zzz}");
        text.AppendLine();
        text.Append(c, $"{album.Artist} / {album.Title}").AppendLine(album.DiscTotal > 1 ? string.Create(c, $" (disc {album.DiscNumber} of {album.DiscTotal})") : "");
        text.AppendLine(album.Identified ? $"Tagged from music-id: MusicBrainz release {album.ReleaseMbid}" : "Not known to music-id: tagged from the disc itself, to be tagged later");
        if (album is { Identified: true, Published.Length: > 0 }) text.AppendLine(c, $"Published           {album.Published}");
        text.AppendLine();
        text.Append(c, $"Drive               {drive.Letter} {drive.Name}").AppendLine(drive.Serial is { } serial ? $" (serial {serial})" : "");
        text.Append(c, $"Read offset         {rip.ReadOffset:+0;-0;0} samples").Append(verification?.FoundOffset is not null ? ", found from CTDB on this disc" : "");
        text.AppendLine(rip.DriveOffset is not { } own ? "" : own.Samples == rip.ReadOffset ? $", {own.From}" : $"; the drive's own: {(own.Samples is { } s ? s.ToString("+0;-0;0", c) + ", " : "")}{own.From}");
        text.AppendLine(c, $"C2 error bits       {(drive.SupportsC2 ? "used" : "not given by the drive")}");
        text.AppendLine(c, $"Read                {(rip.ReadTwice ? "twice, compared (secure)" : "once, at full speed")}, {rip.Speed:0.0}x, in {rip.Elapsed.TotalSeconds:0} s");
        text.AppendLine(c, $"Sectors read again  {rip.Rereads}");
        text.AppendLine();
        text.AppendLine(c, $"Disc ID             {rip.Disc.DiscId} (MusicBrainz), {rip.Disc.FreedbId} (freedb)");
        text.AppendLine(c, $"Table of contents   {Ctdb.Toc(rip.Disc.Layout)}");
        if (rip.Codes.Catalog is { } catalog) text.AppendLine(c, $"Catalog number      {catalog}");
        text.AppendLine();

        if (verification is null) text.AppendLine("CTDB                not asked");
        else if (verification.Lookup.Answer != CtdbAnswer.Found)
            text.AppendLine(c, $"CTDB                {(verification.Lookup.Answer == CtdbAnswer.NotInDatabase ? "doesn't have this disc" : "couldn't be asked")}{(verification.Lookup.Problem is { } p ? $": {p}" : "")}");
        else if (verification.Check is { } check)
            text.AppendLine(c, $"CTDB                {(check.Accurate ? "every track matches" : verification.AnotherPressing ? "has other versions of this disc, not this one" : "not every track matches")}; the disc's CRC {check.DiscCrc:x8}, {check.DiscConfidence} matching");
        text.AppendLine();

        var windows = CtdbCheck.Windows(rip.Disc.Layout);
        text.AppendLine("Track  File                                                      CTDB CRC   CTDB      Read");
        var audio = rip.Disc.Layout.AudioTracks.ToList();
        for (var i = 0; i < audio.Count; i++)
        {
            var track = audio[i];
            var check = verification?.Check?.Tracks.FirstOrDefault(t => t.Number == track.Number);
            var (first, end) = DiscVerifier.Sectors(windows[i].First, windows[i].End, rip.ReadOffset);
            var unverified = Enumerable.Range(Math.Max(0, first), Math.Max(0, end - first)).Count(s => rip.State(s) == SectorState.Unverified);
            var status = check is null ? "-" : check.Accurate ? $"{check.Confidence} match" : "no match";
            var read = unverified > 0 ? $"{unverified} sectors unverified" : verification?.TracksReadAgain.Contains(track.Number) == true ? "read again" : "ok";
            if (verification?.Repaired.GetValueOrDefault(track.Number) is > 0 and var samples) read = $"repaired, {samples} samples";
            if (check is { Accurate: true, Shift: not 0 }) read += string.Create(c, $", {check.Shift:+0;-0} samples on");
            text.AppendLine(c, $"{track.Number,5}  {Fit(files[i], 56),-56}  {(check is null ? "-" : check.Crc.ToString("x8")),-9}  {status,-8}  {read}");
        }
        text.AppendLine();
        if (verification?.Check?.Tracks.Any(t => t is { Accurate: true, Shift: not 0 }) == true)
            text.AppendLine("\"Samples on\": the copies it matches are of a pressing whose audio starts that much later on the disc (or earlier, with a minus).");
        if (verification?.Repaired.Count > 0)
            text.AppendLine("Repaired: samples the drive read wrong were put right with CTDB's repair data, and the track's CRC is then the one people have.");
        var bad = rip.Unverified;
        text.AppendLine(bad.Count == 0 && (verification?.Accurate ?? false)
            ? "Every track is an exact copy: its CRC matches people's reads in CTDB."
            : bad.Count == 0
                ? "Every sector read the same twice or with no error; CTDB couldn't confirm every track."
                : $"{bad.Count} sectors never read the same twice: their tracks may have clicks. Read the disc again, or clean it.");
        return text.ToString();
    }

    private static string Fit(string text, int width) => text.Length <= width ? text : text[..(width - 1)] + "…";
}
