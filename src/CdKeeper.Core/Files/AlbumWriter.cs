using System.Text;
using Strongthium.CdKeeper.Checking;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Flac;
using Strongthium.CdKeeper.Reading;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Files;

/// <summary>Where a disc's files went.</summary>
public sealed record WrittenAlbum(string Folder, IReadOnlyList<string> Files, string? CueSheet, string Log, bool SetAside);

/// <summary>
/// Writes a read disc as an album: one FLAC a track, encoded on every core at once, each decoded again and compared with
/// the disc's audio before it's kept; its tags and cover inside it; cover.jpg, the cue sheet and the log beside them.
/// Files are written under a work name and renamed into place only when they're right, so a stop halfway never leaves
/// a file that looks finished. A folder already holding this disc is never written over: the new copy goes beside it.
/// </summary>
public static class AlbumWriter
{
    /// <summary>Room in each file for its tags and cover to change later without the audio being written again.</summary>
    public const int Padding = 16 * 1024;

    /// <param name="replacing">The files of an earlier read of this same disc, which this read takes the place of (one to
    /// be read again, say): those may be written over. Any other file already there is set aside from.</param>
    public static WrittenAlbum Write(IDiscAudio audio, ICdDrive drive, DiscRip rip, AlbumTags album, Cover? cover, Settings settings,
        Verification? verification, CancellationToken cancel = default, IReadOnlyCollection<string>? replacing = null)
    {
        var replaced = new HashSet<string>((replacing ?? []).Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        var folder = AlbumNames.Folder(settings, album);
        var tracks = audio.Layout.AudioTracks.ToList();
        var names = tracks.Select(t => AlbumNames.FileName(settings, album, album.Tracks.FirstOrDefault(x => x.Number == t.Number)
            ?? new TrackTags(t.Number, $"Track {t.Number}", album.Artists)) + ".flac").ToList();

        // The same disc there already: the new copy goes beside it, in a folder of its own.
        var setAside = false;
        if (names.Select(n => Path.Combine(folder, n)).Any(path => File.Exists(path) && !replaced.Contains(Path.GetFullPath(path))))
        {
            setAside = true;
            var copy = 2;
            while (Directory.Exists($"{folder} (copy {copy})")) copy++;
            folder = $"{folder} (copy {copy})";
        }
        Directory.CreateDirectory(folder);

        var extra = verification?.Check is { } check
            ? check.Tracks.ToDictionary(t => t.Number, t => (IEnumerable<(string, string)>)[("CTDBTRACKCONFIDENCE", $"{t.Confidence}"), ("CTDBDISCCONFIDENCE", $"{check.DiscConfidence}")])
            : [];
        var picture = cover is null ? null : MetadataBlock.Picture(cover.Embedded);
        var vendor = $"Strongthium CD Keeper {Updater.RunningVersion.ToString(4)}";

        var options = new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        Parallel.For(0, tracks.Count, options, i =>
        {
            var track = tracks[i];
            var tags = album.Tracks.FirstOrDefault(t => t.Number == track.Number) ?? new TrackTags(track.Number, $"Track {track.Number}", album.Artists);
            var isrc = rip.Codes.Isrcs.GetValueOrDefault(track.Number);
            if (isrc is not null && tags.Isrc is null) tags = tags with { Isrc = isrc };
            var metadata = new List<MetadataBlock> { MetadataBlock.VorbisComment(vendor, VorbisTags.For(album, tags, extra.GetValueOrDefault(track.Number))) };
            if (picture is not null) metadata.Add(picture);
            metadata.Add(MetadataBlock.Padding(Padding));

            var (first, end) = Range(audio.Layout, track);
            var target = Path.Combine(folder, names[i]);
            var work = target + ".cd-keeper";
            WriteTrack(audio, first, end, work, metadata, cancel);
            File.Move(work, target, overwrite: replaced.Contains(Path.GetFullPath(target)));
        });

        if (cover is not null) File.WriteAllBytes(Path.Combine(folder, ImageInfo.Of(cover.Whole).Mime == "image/png" ? "cover.png" : "cover.jpg"), cover.Whole);
        var discName = AlbumNames.DiscName(album);
        var cuePath = Path.Combine(folder, discName + ".cue");
        File.WriteAllText(cuePath, CueSheet.Write(album, rip.Disc, names, rip.Codes.Indexes, rip.Codes.Catalog, rip.Codes.Isrcs), new UTF8Encoding(true));
        var logPath = Path.Combine(folder, discName + ".log");
        File.WriteAllText(logPath, RipLog.Write(drive, rip, album, verification, names, DateTimeOffset.Now), new UTF8Encoding(true));
        return new WrittenAlbum(folder, [.. names.Select(n => Path.Combine(folder, n))], cuePath, logPath, setAside);
    }

    /// <summary>A track's samples: from its start (index 1) to the next's, so a pregap is at the end of the track before
    /// it, as on the disc; the last to the end of the audio.</summary>
    public static (long First, long End) Range(DiscLayout layout, TrackEntry track)
    {
        var index = layout.Tracks.ToList().IndexOf(track);
        return ((long)track.Start * Cd.SamplesPerSector, (long)layout.End(index) * Cd.SamplesPerSector);
    }

    /// <summary>Encodes one track, then decodes the file and compares it with the audio; a file that doesn't match is
    /// deleted, and the error says so.</summary>
    public static void WriteTrack(IDiscAudio audio, long first, long end, string path, IReadOnlyList<MetadataBlock> metadata, CancellationToken cancel = default)
    {
        var buffer = new byte[Cd.SamplesPerSector * 4 * 64];
        using (var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16))
        using (var encoder = new FlacEncoder(file, metadata))
        {
            for (var at = first; at < end; at += buffer.Length / 4)
            {
                cancel.ThrowIfCancellationRequested();
                var count = (int)Math.Min(buffer.Length / 4, end - at);
                audio.Read(at, buffer.AsSpan(0, count * 4));
                encoder.Write(buffer.AsSpan(0, count * 4));
            }
        }

        // The file as Windows will read it, decoded and compared with the audio, sample for sample.
        var decoder = FlacDecoder.Open(path);
        var at2 = first;
        var same = true;
        try
        {
            decoder.Decode(chunk =>
            {
                if (!same) return;
                var expected = new byte[chunk.Length];
                audio.Read(at2, expected);
                same = chunk.SequenceEqual(expected);
                at2 += chunk.Length / 4;
            });
        }
        catch (InvalidDataException)
        {
            same = false;
        }
        if (!same || at2 != end)
        {
            File.Delete(path);
            throw new InvalidDataException($"{Path.GetFileName(path)} didn't decode back to the disc's audio, so it wasn't kept.");
        }
    }
}
