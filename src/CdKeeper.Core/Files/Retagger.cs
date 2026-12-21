using System.Text;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Flac;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Files;

/// <summary>
/// Tags a kept album again, without the disc: when music-id has come to know it, or another pressing is picked. Each
/// file's tags and cover are put in place of the old ones, in the room the old ones and the padding took when they fit
/// (the audio isn't touched), or in a new copy of the file that takes its place when they don't. The files, and the
/// folder, are then named for the new tags, and the cue sheet written again.
/// </summary>
public static class Retagger
{
    /// <summary>Tags carried from the old tags to the new: what checking the read found, which the new tags can't know.</summary>
    private static readonly string[] Kept = ["CTDBTRACKCONFIDENCE", "CTDBDISCCONFIDENCE"];

    public static WrittenAlbum Retag(IReadOnlyList<string> files, DiscInfo disc, AlbumTags album, Cover? cover, Settings settings,
        IReadOnlyDictionary<(int Track, int Index), int>? indexes = null)
    {
        var tracks = disc.Layout.AudioTracks.ToList();
        if (files.Count != tracks.Count) throw new ArgumentException($"The disc has {tracks.Count} audio tracks, and {files.Count} files were given.");
        var oldFolder = Path.GetDirectoryName(Path.GetFullPath(files[0]))!;
        var folder = AlbumNames.Folder(settings, album);
        var vendor = $"Strongthium CD Keeper {Updater.RunningVersion.ToString(4)}";
        var picture = cover is null ? null : MetadataBlock.Picture(cover.Embedded);
        var trackTags = tracks.Select(t => album.Tracks.FirstOrDefault(x => x.Number == t.Number) ?? new TrackTags(t.Number, $"Track {t.Number}", album.Artists)).ToList();
        var names = trackTags.Select(t => AlbumNames.FileName(settings, album, t) + ".flac").ToList();

        // Another disc of the album there already is joined. The same files there already (this disc, kept twice) are
        // left alone, and these go beside them.
        var moving = !SameFolder(oldFolder, folder);
        if (moving && names.Any(n => File.Exists(Path.Combine(folder, n))))
        {
            var copy = 2;
            while (Directory.Exists($"{folder} (copy {copy})")) copy++;
            folder = $"{folder} (copy {copy})";
        }
        // This disc's own cue sheet and log, found before anything moves: other discs' can be in the same folder.
        var (oldCue, oldLog) = OwnSheets(oldFolder, Path.GetFileName(files[0]));
        Directory.CreateDirectory(folder);

        // Tagged where they are, moved under work names, then given their own: the new names can be the old ones swapped.
        var work = new List<string>();
        for (var i = 0; i < tracks.Count; i++)
        {
            var path = files[i];
            var old = new FlacDecoder(File.ReadAllBytes(path));
            var carried = old.Metadata.Where(b => b.Type == MetadataBlock.VorbisCommentType)
                .SelectMany(b => MetadataBlock.ReadVorbisComment(b.Data, out _)).Where(t => Kept.Contains(t.Name)).ToList();
            var blocks = new List<MetadataBlock> { MetadataBlock.VorbisComment(vendor, VorbisTags.For(album, trackTags[i], carried)) };
            if (picture is not null) blocks.Add(picture);
            else blocks.AddRange(old.Metadata.Where(b => b.Type == MetadataBlock.PictureType));
            Rewrite(path, blocks);
            var moved = Path.Combine(folder, names[i] + ".cd-keeper-move");
            File.Move(path, moved, overwrite: true);
            work.Add(moved);
        }
        for (var i = 0; i < work.Count; i++) File.Move(work[i], Path.Combine(folder, names[i]), overwrite: !moving);

        var discName = AlbumNames.DiscName(album);
        if (cover is not null) File.WriteAllBytes(Path.Combine(folder, ImageInfo.Of(cover.Whole).Mime == "image/png" ? "cover.png" : "cover.jpg"), cover.Whole);
        else if (moving)
            foreach (var oldCover in Directory.GetFiles(oldFolder, "cover.*"))
                if (!File.Exists(Path.Combine(folder, Path.GetFileName(oldCover)))) File.Copy(oldCover, Path.Combine(folder, Path.GetFileName(oldCover)));
        if (oldCue is not null) File.Delete(oldCue);
        var cuePath = Path.Combine(folder, discName + ".cue");
        File.WriteAllText(cuePath, CueSheet.Write(album, disc, names, indexes ?? new Dictionary<(int, int), int>(), disc.Catalog, disc.Isrcs), new UTF8Encoding(true));
        // The log tells how the disc was read: it keeps its words, under the album's new name.
        var logPath = Path.Combine(folder, discName + ".log");
        if (oldLog is not null && !string.Equals(oldLog, logPath, StringComparison.OrdinalIgnoreCase)) File.Move(oldLog, logPath, overwrite: true);

        // The old folder goes once no album is left in it: another disc's files keep it, and its cover.
        if (moving && !Directory.EnumerateFiles(oldFolder, "*.flac").Any())
        {
            foreach (var oldCover in Directory.GetFiles(oldFolder, "cover.*")) File.Delete(oldCover);
            DeleteEmptyParents(oldFolder, settings.MusicFolder);
        }
        return new WrittenAlbum(folder, [.. names.Select(n => Path.Combine(folder, n))], cuePath, logPath, false);
    }

    internal static bool SameFolder(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>The cue sheet that names a disc's first file, and the log beside it; with no such cue sheet, the folder's
    /// log, when it has only one.</summary>
    internal static (string? Cue, string? Log) OwnSheets(string folder, string firstFile)
    {
        var line = $"FILE \"{firstFile}\"";
        foreach (var cue in Directory.GetFiles(folder, "*.cue"))
        {
            if (!File.ReadAllText(cue).Contains(line, StringComparison.Ordinal)) continue;
            var log = Path.ChangeExtension(cue, ".log");
            return (cue, File.Exists(log) ? log : null);
        }
        var logs = Directory.GetFiles(folder, "*.log");
        return (null, logs.Length == 1 ? logs[0] : null);
    }

    /// <summary>
    /// Puts new metadata blocks in a FLAC file in place of all but its STREAMINFO. When they fit in the room the old ones
    /// took, with a padding block for what's left, only that room is written; otherwise the file is written again, to a
    /// work name first, which then takes its place.
    /// </summary>
    public static void Rewrite(string path, IReadOnlyList<MetadataBlock> blocks)
    {
        var file = File.ReadAllBytes(path);
        var decoder = new FlacDecoder(file);
        const int StreamInfoEnd = 4 + 4 + 34;
        var room = decoder.AudioStart - StreamInfoEnd;
        var needed = blocks.Sum(b => 4 + b.Data.Length);
        using var region = new MemoryStream();
        var streamInfo = file.AsSpan(8, 34).ToArray();
        if (needed + 4 <= room)
        {
            foreach (var block in blocks) block.Write(region, last: false);
            MetadataBlock.Padding(room - needed - 4).Write(region, last: true);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Write);
            stream.Position = StreamInfoEnd;
            stream.Write(region.ToArray());
            return;
        }
        var work = path + ".cd-keeper";
        using (var output = File.Create(work))
        {
            output.Write("fLaC"u8);
            MetadataBlock.StreamInfo(streamInfo).Write(output, last: false);
            foreach (var block in blocks) block.Write(output, last: false);
            MetadataBlock.Padding(AlbumWriter.Padding).Write(output, last: true);
            output.Write(file.AsSpan(decoder.AudioStart));
        }
        File.Move(work, path, overwrite: true);
    }

    internal static void DeleteEmptyParents(string folder, string root)
    {
        var top = Path.GetFullPath(root).TrimEnd('\\');
        while (!string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), top, StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
            folder = Path.GetDirectoryName(folder)!;
        }
    }
}
