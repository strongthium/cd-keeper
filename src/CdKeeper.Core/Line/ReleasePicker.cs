using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Line;

/// <summary>
/// Picks the release a disc is, when its disc ID is on several (pressings, countries, reissues): the one whose barcode
/// is the disc's catalog number; then a set other discs of which are kept; then the one with the most of the disc's ISRCs; then the one whose names are its
/// CD-Text's; then the settings' preferred countries; then music-id's own order (official, not a compilation, earliest).
/// A match by disc ID always comes before one by track lengths.
/// </summary>
public static class ReleasePicker
{
    public static DiscMatch? Pick(IReadOnlyList<DiscMatch> matches, DiscInfo disc, string? catalog, IReadOnlyDictionary<int, string> isrcs, IReadOnlyList<string> preferredCountries,
        Func<AlbumTags, bool>? completesSet = null)
    {
        if (matches.Count == 0) return null;
        var discIsrcs = isrcs.Values.Concat(disc.Isrcs.Values).ToHashSet();
        var text = disc.CdText;
        return matches
            .Select((match, order) => (Match: match, Order: order))
            .OrderByDescending(m => m.Match.By == "discid")
            .ThenByDescending(m => catalog is not null && Digits(m.Match.Album.Barcode) == Digits(catalog))
            .ThenByDescending(m => completesSet?.Invoke(m.Match.Album) == true)
            .ThenByDescending(m => m.Match.Album.Tracks.Count(t => t.Isrc is not null && discIsrcs.Contains(t.Isrc)))
            .ThenByDescending(m => text is null ? 0 : Likeness(m.Match.Album, text))
            .ThenBy(m => m.Match.Album.Country is { } country && preferredCountries.Contains(country, StringComparer.OrdinalIgnoreCase)
                ? preferredCountries.ToList().FindIndex(c => string.Equals(c, country, StringComparison.OrdinalIgnoreCase)) : int.MaxValue)
            .ThenByDescending(m => m.Match.Score)
            .ThenBy(m => m.Order)
            .First().Match;
    }

    /// <summary>A barcode's digits, with the leading zero of a 13-digit EAN for a 12-digit UPC: they're the same code.</summary>
    private static string? Digits(string? code)
    {
        if (code is null) return null;
        var digits = new string([.. code.Where(char.IsAsciiDigit)]);
        return digits.Length == 13 && digits[0] == '0' ? digits[1..] : digits;
    }

    /// <summary>How many of the album's title and track titles the disc's CD-Text has too, ignoring case.</summary>
    private static int Likeness(AlbumTags album, CdTextInfo text)
    {
        static string Key(string s) => new([.. s.ToLowerInvariant().Where(char.IsLetterOrDigit)]);
        var likeness = text.Album is { } title && Key(title) == Key(album.Title) ? 2 : 0;
        foreach (var track in album.Tracks)
            if (text.Titles.TryGetValue(track.Number, out var t) && Key(t) == Key(track.Title)) likeness++;
        return likeness;
    }
}

/// <summary>The settings, and saving them, for every line at once and the window: one change at a time.</summary>
public sealed class SettingsStore(Settings settings, string? path, OffsetList? offsets = null)
{
    // None for the sample, which shows no PC's drives.
    private readonly OffsetList offsets = offsets ?? new OffsetList("");
    private readonly Lock gate = new();

    public Settings Settings { get; } = settings;

    /// <summary>Changes the settings and saves them (no file: the sample, or the tests, which save nothing).</summary>
    public void Update(Action<Settings> change)
    {
        lock (gate)
        {
            change(Settings);
            if (path is not null) Settings.Save(path);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The settings changed, on any thread: a page showing them shows them again.</summary>
    public event EventHandler? Changed;

    public void Save() => Update(_ => { });

    /// <summary>A drive's read offset, and where it comes from.</summary>
    public DriveOffset Offset(ICdDrive drive)
    {
        lock (gate) return DriveOffsets.Of(offsets, drive.Name, drive.Serial, Settings.Drives.GetValueOrDefault(CdKeeper.Settings.DriveKey(drive.Name, drive.Serial)));
    }

    /// <summary>Sets a drive's read offset as typed; null forgets what was typed or learned, so it's the list's again, or
    /// learned again.</summary>
    public void SetReadOffset(ICdDrive drive, int? offset) => Update(s =>
    {
        if (offset is null && Offset(drive).Source == OffsetSource.Learned) offsets.Forget(drive.Name, drive.Serial);
        var own = Own(s, drive);
        own.ReadOffset = offset;
        own.OffsetSource = offset is null ? null : OffsetSource.Typed;
        own.KeyDiscs = [];
    });

    /// <summary>Takes in a disc CTDB has, which matched it at these read offsets (<see cref="DriveOffsets.Learn"/>).</summary>
    public void LearnOffset(ICdDrive drive, string discId, IReadOnlyCollection<int> offsets)
    {
        var learned = false;
        lock (gate)
        {
            // Nearly every disc teaches nothing new: then nothing is saved.
            var own = Settings.Drives.GetValueOrDefault(CdKeeper.Settings.DriveKey(drive.Name, drive.Serial)) ?? new DriveSettings { Use = Settings.Uses(drive) };
            learned = DriveOffsets.Learn(this.offsets, drive.Name, drive.Serial, own, discId, offsets);
            if (learned && own is { OffsetSource: OffsetSource.Learned, ReadOffset: { } samples }) this.offsets.Save(drive.Name, drive.Serial, samples);
            if (learned) Settings.Drives[CdKeeper.Settings.DriveKey(drive.Name, drive.Serial)] = own;
        }
        if (learned) Save();
    }

    private static DriveSettings Own(Settings settings, ICdDrive drive)
    {
        var key = CdKeeper.Settings.DriveKey(drive.Name, drive.Serial);
        if (!settings.Drives.TryGetValue(key, out var own)) settings.Drives[key] = own = new DriveSettings { Use = settings.Uses(drive) };
        return own;
    }
}
