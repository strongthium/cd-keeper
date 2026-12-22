using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper;

/// <summary>A drive's own settings, by its model and serial number: whether it's used, and its read offset in samples when
/// it was typed in or learned (null: AccurateRip's list has it, or it's still being learned). <see cref="DriveOffsets"/>
/// makes sense of them.</summary>
public sealed class DriveSettings
{
    public bool Use { get; set; } = true;
    public int? ReadOffset { get; set; }
    public OffsetSource? OffsetSource { get; set; }
    /// <summary>The discs read so far towards learning the offset.</summary>
    public List<KeyDisc> KeyDiscs { get; set; } = [];
}

/// <summary>When to ask which album a disc was, once it's kept: every time, only when it could be more than one (or
/// music-id has none), or never. Whatever's answered, or if nothing is, the disc is kept, and the next one read.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AskAlbum>))]
public enum AskAlbum { Always, WhenUnsure, Never }

/// <summary>
/// CD Keeper's settings, in <c>%AppData%\cd-keeper\settings.json</c>. Every one has a default, so a missing file, or a
/// missing value in it, is the defaults. The music-id key is kept protected for this Windows account (<see cref="Secrets"/>).
/// </summary>
public sealed class Settings
{
    public static string DefaultPath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "cd-keeper", "settings.json");

    public static string DefaultMusicFolder { get; } = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);

    /// <summary>music-id's own address when it runs on this PC.</summary>
    public const string DefaultMusicId = "http://127.0.0.1:7845";

    // ---- Where the albums go ----

    public string MusicFolder { get; set; } = DefaultMusicFolder;
    public string FolderPattern { get; set; } = @"{album artist}\{album} ({year})";
    public string FilePattern { get; set; } = "{track} {title}";
    /// <summary>Each disc's own folder in the album's, for an album of more than one disc. Blank, or without {disc}, they
    /// all go in the album's folder.</summary>
    public string DiscFolderPattern { get; set; } = "Disk {disc}";
    /// <summary>The files of an album of more than one disc, when its discs have no folders of their own.</summary>
    public string DiscFilePattern { get; set; } = "{disc}-{track} {title}";

    // ---- The line ----

    public bool StartOnInsert { get; set; } = true;
    public bool EjectWhenDone { get; set; } = true;
    /// <summary>How long secure re-reads may take on one disc before it's ejected and marked for a re-rip.</summary>
    public int DiscTimeLimitMinutes { get; set; } = 10;
    /// <summary>How many times a sector that reads differently is read again before it counts as unreadable.</summary>
    public int RereadLimit { get; set; } = 16;
    public bool IncludeVirtualDrives { get; set; }
    /// <summary>By "model|serial".</summary>
    public Dictionary<string, DriveSettings> Drives { get; set; } = [];

    // ---- Checking ----

    public bool CheckCtdb { get; set; } = true;
    /// <summary>Off until AccurateRip has agreed to CD Keeper asking it.</summary>
    public bool CheckAccurateRip { get; set; }

    // ---- Tags ----

    /// <summary>The music-id server CD Keeper asks which disc it is: the only place it gets MusicBrainz's and AcoustID's
    /// data from.</summary>
    public string MusicIdAddress { get; set; } = DefaultMusicId;
    /// <summary>The key, protected for this Windows account: read and set it through <see cref="MusicIdKey"/>.</summary>
    public string? MusicIdKeyProtected { get; set; }
    /// <summary>The longest side of the cover put in each file, in pixels; the whole one goes beside them as cover.jpg.</summary>
    public int CoverSize { get; set; } = 1200;
    /// <summary>Whether the rest of a release's art goes in each file too: its back, its booklet, the disc.</summary>
    public bool AllArt { get; set; } = true;
    /// <summary>When to show the list of albums a disc could be, once it's done.</summary>
    public AskAlbum AskAlbum { get; set; } = AskAlbum.Always;
    /// <summary>Countries to prefer when a disc was released in several, as ISO 3166 codes, such as CA or GB.</summary>
    public List<string> PreferredCountries { get; set; } = [];

    // ---- The window ----

    /// <summary>How many discs the Kept and Queue pages list, the most recent; 0 for all of them.</summary>
    public int ListLength { get; set; } = 20;
    /// <summary>Closing the window leaves CD Keeper working in the tray; Quit is in its icon's menu.</summary>
    public bool CloseToTray { get; set; } = true;
    /// <summary>A notice from the tray when a disc is kept, or needs a hand, while the window isn't in front.</summary>
    public bool Notify { get; set; } = true;
    /// <summary>A sound then too, window or not.</summary>
    public bool Sound { get; set; } = true;
    /// <summary>The tray has said, once, that closing the window leaves CD Keeper working there.</summary>
    public bool ToldAboutTray { get; set; }

    [JsonIgnore]
    public string? MusicIdKey
    {
        get => MusicIdKeyProtected is { Length: > 0 } text ? Secrets.Unprotect(text) : null;
        set => MusicIdKeyProtected = string.IsNullOrEmpty(value) ? null : Secrets.Protect(value);
    }

    /// <summary>The music-id address, if it's one: http or https, with a host.</summary>
    [JsonIgnore]
    public Uri? MusicIdUri => Uri.TryCreate(MusicIdAddress.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0 ? uri : null;

    public static string DriveKey(string model, string? serial) => $"{model}|{serial}";

    /// <summary>Whether a drive is used: as it was switched, or else every real drive, and virtual ones when
    /// <see cref="IncludeVirtualDrives"/> says so.</summary>
    public bool Uses(global::Strongthium.CdKeeper.Drives.ICdDrive drive) =>
        Drives.TryGetValue(DriveKey(drive.Name, drive.Serial), out var own) ? own.Use : !drive.IsVirtual || IncludeVirtualDrives;

    /// <summary>Switches a drive on or off, keeping its other settings.</summary>
    public void Use(global::Strongthium.CdKeeper.Drives.ICdDrive drive, bool use)
    {
        var key = DriveKey(drive.Name, drive.Serial);
        if (!Drives.TryGetValue(key, out var own)) Drives[key] = own = new DriveSettings();
        own.Use = use;
    }

    /// <summary>Written by the source generator, so that trimming the program can't take away what reading needs.</summary>
    private static readonly SettingsJson Json = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = null,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    /// <summary>Reads the settings. A file that isn't there gives the defaults; one that can't be read gives the defaults
    /// too, and says why in <paramref name="problem"/>, so the program still starts.</summary>
    public static Settings Load(string path, out string? problem)
    {
        problem = null;
        if (!File.Exists(path)) return new Settings();
        try
        {
            var settings = JsonSerializer.Deserialize(File.ReadAllText(path), Json.Settings) ?? new Settings();
            settings.Drives ??= [];
            foreach (var drive in settings.Drives.Values) drive.KeyDiscs ??= [];
            settings.PreferredCountries ??= [];
            return settings;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            problem = $"{path} couldn't be read ({exception.Message}), so the defaults are used.";
            return new Settings();
        }
    }

    /// <summary>Writes the settings: to a new file first, which then takes the old one's place, so a failure halfway never
    /// leaves half a file.</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var fresh = path + ".new";
        File.WriteAllText(fresh, JsonSerializer.Serialize(this, Json.Settings));
        File.Move(fresh, path, overwrite: true);
    }
}

[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
