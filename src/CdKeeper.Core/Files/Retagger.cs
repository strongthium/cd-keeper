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
        var oldFolder = Path.GetDirectoryName(files[0])!;
        var folder = AlbumNames.Folder(settings, album);
        var vendor = $"Strongthium CD Keeper {Updater.RunningVersion.ToString(4)}";
        var picture = cover is null ? null : MetadataBlock.Picture(cover.Embedded);

        // The folder first, so the files keep their names while it moves; then each file in it.
        if (!string.Equals(Path.GetFullPath(oldFolder), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
        {
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            {
                var copy = 2;
                while (Directory.Exists($"{folder} (copy {copy})")) copy++;
                folder = $"{folder} (copy {copy})";
            }
            Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
            if (Directory.Exists(folder)) Directory.Delete(folder);
            Directory.Move(oldFolder, folder);
            DeleteEmptyParents(Path.GetDirectoryName(oldFolder)!, settings.MusicFolder);
        }

        var names = new List<string>();
        for (var i = 0; i < tracks.Count; i++)
        {
            var path = Path.Combine(folder, Path.GetFileName(files[i]));
            var tags = album.Tracks.FirstOrDefault(t => t.Number == tracks[i].Number) ?? new TrackTags(tracks[i].Number, $"Track {tracks[i].Number}", album.Artists);
            var old = new FlacDecoder(File.ReadAllBytes(path));
            var carried = old.Metadata.Where(b => b.Type == MetadataBlock.VorbisCommentType)
                .SelectMany(b => MetadataBlock.ReadVorbisComment(b.Data, out _)).Where(t => Kept.Contains(t.Name)).ToList();
            var blocks = new List<MetadataBlock> { MetadataBlock.VorbisComment(vendor, VorbisTags.For(album, tags, carried)) };
            if (picture is not null) blocks.Add(picture);
            else blocks.AddRange(old.Metadata.Where(b => b.Type == MetadataBlock.PictureType));
            Rewrite(path, blocks);
            var name = AlbumNames.FileName(settings, album, tags) + ".flac";
            var target = Path.Combine(folder, name);
            if (!string.Equals(path, target, StringComparison.OrdinalIgnoreCase)) File.Move(path, target);
            else if (path != target) File.Move(path, target, overwrite: true);
            names.Add(name);
        }

        if (cover is not null) File.WriteAllBytes(Path.Combine(folder, ImageInfo.Of(cover.Whole).Mime == "image/png" ? "cover.png" : "cover.jpg"), cover.Whole);
        var discName = AlbumNames.DiscName(album);
        foreach (var oldCue in Directory.GetFiles(folder, "*.cue")) File.Delete(oldCue);
        var cuePath = Path.Combine(folder, discName + ".cue");
        File.WriteAllText(cuePath, CueSheet.Write(album, disc, names, indexes ?? new Dictionary<(int, int), int>(), disc.Catalog, disc.Isrcs), new UTF8Encoding(true));
        // The log tells how the disc was read: it keeps its words, under the album's new name.
        var log = Directory.GetFiles(folder, "*.log").FirstOrDefault();
        var logPath = Path.Combine(folder, discName + ".log");
        if (log is not null && !string.Equals(log, logPath, StringComparison.OrdinalIgnoreCase)) File.Move(log, logPath, overwrite: true);
        return new WrittenAlbum(folder, [.. names.Select(n => Path.Combine(folder, n))], cuePath, logPath, false);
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

    private static void DeleteEmptyParents(string folder, string root)
    {
        var top = Path.GetFullPath(root).TrimEnd('\\');
        while (!string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), top, StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
            folder = Path.GetDirectoryName(folder)!;
        }
    }
}
