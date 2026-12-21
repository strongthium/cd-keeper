using Strongthium.CdKeeper.Checking;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Flac;

namespace Strongthium.CdKeeper.Files;

/// <summary>
/// A kept album's audio, read back from its files, to be checked later (against CTDB, when it couldn't be asked while
/// the disc was read): each audio track's file holds its samples from its start to the next track's, as AlbumWriter
/// writes them. Before track 1, and anywhere no file covers, is silence. The last two tracks read are kept decoded.
/// </summary>
public sealed class AlbumAudio : IDiscAudio
{
    private readonly List<(long First, long End, string Path)> files = [];
    private readonly LinkedList<(string Path, byte[] Audio)> decoded = new();

    public AlbumAudio(DiscLayout layout, IReadOnlyList<string> trackFiles)
    {
        Layout = layout;
        var tracks = layout.AudioTracks.ToList();
        if (tracks.Count != trackFiles.Count) throw new ArgumentException($"The disc has {tracks.Count} audio tracks, and {trackFiles.Count} files were given.");
        for (var i = 0; i < tracks.Count; i++)
        {
            var (first, end) = AlbumWriter.Range(layout, tracks[i]);
            files.Add((first, end, trackFiles[i]));
        }
    }

    public DiscLayout Layout { get; }

    public void Read(long first, Span<byte> into, int shift = 0)
    {
        into.Clear();
        var start = first + shift;
        var stop = start + into.Length / 4;
        foreach (var (fileFirst, fileEnd, path) in files)
        {
            var from = Math.Max(start, fileFirst);
            var to = Math.Min(stop, fileEnd);
            if (to <= from) continue;
            var audio = Decoded(path);
            var available = Math.Min(to, fileFirst + audio.Length / 4);
            if (available <= from) continue;
            audio.AsSpan((int)((from - fileFirst) * 4), (int)((available - from) * 4)).CopyTo(into[(int)((from - start) * 4)..]);
        }
    }

    private byte[] Decoded(string path)
    {
        foreach (var entry in decoded)
            if (entry.Path == path) return entry.Audio;
        var audio = FlacDecoder.Open(path).DecodeAll();
        decoded.AddFirst((path, audio));
        if (decoded.Count > 2) decoded.RemoveLast();
        return audio;
    }
}
