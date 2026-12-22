using Strongthium.CdKeeper.Checking;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Flac;

namespace Strongthium.CdKeeper.Files;

/// <summary>
/// A kept album's audio, decoded once into a work file, so all of its tracks can be checked at the same time. The work
/// file goes when it's closed.
/// </summary>
public sealed class FiledAudio : IDiscAudio, IDisposable
{
    private readonly Reading.AudioStore store;

    public FiledAudio(DiscLayout layout, IReadOnlyList<string> trackFiles, string? workFile)
    {
        Layout = layout;
        var tracks = layout.AudioTracks.ToList();
        if (tracks.Count != trackFiles.Count) throw new InvalidDataException($"The disc has {tracks.Count} audio tracks, and {trackFiles.Count} files were given.");
        store = new Reading.AudioStore(layout.AudioEnd, workFile);
        try
        {
            Parallel.For(0, tracks.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) }, i =>
            {
                var (first, end) = AlbumWriter.Range(layout, tracks[i]);
                var audio = FlacDecoder.Open(trackFiles[i]).DecodeAll();
                if (audio.Length != (end - first) * 4) throw new InvalidDataException($"{Path.GetFileName(trackFiles[i])} isn't as long as the disc's track.");
                store.Write(tracks[i].Start, audio);
            });
        }
        catch (AggregateException exception) when (exception.InnerException is InvalidDataException or IOException)
        {
            store.Dispose();
            throw new InvalidDataException(exception.InnerException.Message, exception.InnerException);
        }
    }

    public DiscLayout Layout { get; }

    public void Read(long first, Span<byte> into, int shift = 0) => store.Samples(first, into, shift);

    public void Dispose() => store.Dispose();
}
