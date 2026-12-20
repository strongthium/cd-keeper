namespace Strongthium.CdKeeper.Drives;

/// <summary>
/// A CD drive: what's in it, and its audio, read sector by sector. Every drive has a line of its own, so a drive is used
/// by one thread at a time; several drives are read at once.
/// </summary>
public interface ICdDrive : IDisposable
{
    /// <summary>Where Windows finds it, such as <c>\\.\F:</c>; for a made-up drive, its own name.</summary>
    string Path { get; }

    /// <summary>Its letter, such as <c>F:</c>, as Explorer shows it.</summary>
    string Letter { get; }

    /// <summary>Its maker and model, as it says them, such as "ASUS SBW-06D2X-U".</summary>
    string Name { get; }

    /// <summary>Its serial number, when it says one: with the model it tells drives of the same model apart, for their
    /// read offsets.</summary>
    string? Serial { get; }

    /// <summary>A drive that a program makes up from disc images, such as Alcohol's or Daemon Tools': left out unless the
    /// settings say otherwise.</summary>
    bool IsVirtual { get; }

    /// <summary>Whether it sends C2 error bits with the audio, so a bad spot is found in the same read.</summary>
    bool SupportsC2 { get; }

    /// <summary>The most sectors it reads in one go.</summary>
    int MaxSectorsPerRead { get; }

    /// <summary>A disc was put in or taken out, or the tray opened. Raised on any thread.</summary>
    event EventHandler? MediaChanged;

    /// <summary>The table of contents of the disc in it; null when there's no disc, or it isn't a CD.</summary>
    DiscLayout? ReadLayout();

    /// <summary>The disc's CD-Text, as the drive sends it (READ TOC format 5, with its header); null when it has none, or
    /// the drive doesn't read it.</summary>
    byte[]? ReadCdText();

    /// <summary>The disc's catalog number (its barcode, 13 digits), when the disc has one.</summary>
    string? ReadCatalog();

    /// <summary>A track's ISRC, when the disc has one for it.</summary>
    string? ReadIsrc(int track);

    /// <summary>
    /// Reads <paramref name="count"/> sectors from <paramref name="sector"/>: 2,352 bytes of audio each into
    /// <paramref name="audio"/>, and, when <paramref name="c2"/> isn't empty and the drive has them, 294 bytes of C2 error
    /// bits each, and, when <paramref name="q"/> isn't empty and the drive sends it, 16 bytes of Q sub-channel each
    /// (<see cref="SubChannel"/>; zeros when it doesn't). <paramref name="fresh"/> asks the drive for the disc itself
    /// rather than its cache, for reading a sector again. Throws <see cref="DriveReadException"/> for a sector the drive
    /// can't read.
    /// </summary>
    void Read(int sector, int count, Span<byte> audio, Span<byte> c2, Span<byte> q = default, bool fresh = false);

    /// <summary>Whether it sends the Q sub-channel with the audio: known for sure once it has been asked.</summary>
    bool SupportsQ { get; }

    /// <summary>Asks for a reading speed, in kilobytes a second (176 is 1x); null asks for its fastest.</summary>
    void SetSpeed(int? kilobytesPerSecond);

    /// <summary>Opens the tray, or pushes the disc out.</summary>
    void Eject();
}

/// <summary>Everything a disc says about itself, read from any drive.</summary>
public static class DiscReading
{
    /// <summary>
    /// The disc in the drive: its table of contents and its CD-Text, which take about a second; with
    /// <paramref name="codes"/>, its catalog number and each audio track's ISRC too. Those take the drive seconds each
    /// (6 to 7 a track on an ASUS SBW-06D2X-U), as it scans the disc's sub-channel for them, so they're left for reading
    /// the audio, whose sub-channel carries them for nothing. A drive that won't read the extras, or a disc without them,
    /// leaves them out. Null when there's no audio CD in the drive.
    /// </summary>
    public static DiscInfo? Read(ICdDrive drive, bool codes = false)
    {
        var layout = drive.ReadLayout();
        if (layout is null || !layout.AudioTracks.Any()) return null;
        var cdText = Extra(() => drive.ReadCdText() is { } packs ? CdText.Read(packs) : null);
        var catalog = codes ? Extra(drive.ReadCatalog) : null;
        var isrcs = new Dictionary<int, string>();
        if (codes)
            foreach (var track in layout.AudioTracks)
                if (Extra(() => drive.ReadIsrc(track.Number)) is { } isrc) isrcs[track.Number] = isrc;
        // An ISRC names one recording: one given for two tracks is a drive repeating what it read before, not the disc's.
        foreach (var repeated in isrcs.GroupBy(p => p.Value).Where(g => g.Count() > 1).SelectMany(g => g).ToList()) isrcs.Remove(repeated.Key);
        return new DiscInfo(layout, cdText, catalog, isrcs);
    }

    private static T? Extra<T>(Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (IOException)
        {
            return null;
        }
    }
}

/// <summary>A sector the drive couldn't read.</summary>
public sealed class DriveReadException(int sector, string message) : IOException(message)
{
    public int Sector { get; } = sector;
}
