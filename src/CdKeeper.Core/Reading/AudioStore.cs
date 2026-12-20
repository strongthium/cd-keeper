using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.Reading;

/// <summary>
/// A disc's audio as the drive read it, sector by sector, before its read offset is corrected: in a work file beside
/// the albums (a whole CD is up to 850 MB, too much to hold in memory for several drives at once), or in memory for
/// the tests. The file is deleted when the store is closed.
/// </summary>
public sealed class AudioStore : IDisposable
{
    private readonly FileStream? file;
    private readonly byte[]? memory;

    /// <summary>A store for sectors 0 to <paramref name="sectors"/> - 1: in <paramref name="path"/>, or in memory when null.</summary>
    public AudioStore(int sectors, string? path = null)
    {
        Sectors = sectors;
        var length = (long)sectors * Cd.SectorBytes;
        if (path is null)
        {
            memory = new byte[length];
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose | FileOptions.RandomAccess);
        file.SetLength(length);
    }

    public int Sectors { get; }

    public void Write(int sector, ReadOnlySpan<byte> audio)
    {
        if (sector < 0 || sector + audio.Length / Cd.SectorBytes > Sectors) throw new ArgumentOutOfRangeException(nameof(sector));
        var at = (long)sector * Cd.SectorBytes;
        if (memory is not null) audio.CopyTo(memory.AsSpan((int)at));
        else RandomAccess.Write(file!.SafeFileHandle, audio, at);
    }

    public void Read(int sector, Span<byte> into)
    {
        if (sector < 0 || sector + into.Length / Cd.SectorBytes > Sectors) throw new ArgumentOutOfRangeException(nameof(sector));
        var at = (long)sector * Cd.SectorBytes;
        if (memory is not null) memory.AsSpan((int)at, into.Length).CopyTo(into);
        else RandomAccess.Read(file!.SafeFileHandle, into, at);
    }

    /// <summary>
    /// The disc's samples from <paramref name="first"/>, corrected for a drive with this read offset correction: the
    /// disc's sample n is the drive's n + offset. What the drive couldn't give (before its first sector, or past the last
    /// it could read) is silence, as every ripper fills it.
    /// </summary>
    public void Samples(long first, Span<byte> into, int offset)
    {
        const int SampleBytes = 4;
        var count = into.Length / SampleBytes;
        var raw = first + offset;
        var total = (long)Sectors * Cd.SamplesPerSector;
        into.Clear();
        var from = Math.Max(raw, 0);
        var to = Math.Min(raw + count, total);
        if (to <= from) return;
        var target = into.Slice((int)((from - raw) * SampleBytes), (int)((to - from) * SampleBytes));
        var at = from * SampleBytes;
        if (memory is not null) memory.AsSpan((int)at, target.Length).CopyTo(target);
        else RandomAccess.Read(file!.SafeFileHandle, target, at);
    }

    public void Dispose() => file?.Dispose();
}
