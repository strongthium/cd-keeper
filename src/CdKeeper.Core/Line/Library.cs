using System.Text.Json;
using System.Text.Json.Serialization;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Line;

/// <summary>How a kept disc stands.</summary>
public enum DiscStanding
{
    /// <summary>Kept, tagged from music-id, and every track checked (CTDB, or read twice the same).</summary>
    Kept,
    /// <summary>Kept, but music-id didn't know it: tagged from the disc itself, waiting to be tagged.</summary>
    NeedsTags,
    /// <summary>Kept, but some of it never read the same twice, or didn't match CTDB: to be read again.</summary>
    ReadAgain,
}

/// <summary>
/// A disc CD Keeper has kept: enough to know it again (its disc ID), to tag it again without the disc (its table of
/// contents and codes), and where its files are.
/// </summary>
public sealed class DiscRecord
{
    public string DiscId { get; set; } = "";
    public DateTimeOffset When { get; set; }
    public DiscStanding Standing { get; set; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string? ReleaseMbid { get; set; }
    public int DiscNumber { get; set; } = 1;
    public int DiscTotal { get; set; } = 1;
    public string Folder { get; set; } = "";
    public List<string> Files { get; set; } = [];
    /// <summary>Each track: number, start, whether it's audio, pre-emphasis, copy permitted; then the lead-out.</summary>
    public List<int[]> Tracks { get; set; } = [];
    public int LeadOut { get; set; }
    public string? Catalog { get; set; }
    public Dictionary<int, string> Isrcs { get; set; } = [];
    /// <summary>Where each track's indexes start: "track.index" to sector.</summary>
    public Dictionary<string, int> Indexes { get; set; } = [];
    /// <summary>What happened, in a line: "Every track matches CTDB (18)", "3 sectors never read the same twice".</summary>
    public string Result { get; set; } = "";
    public bool Accurate { get; set; }
    /// <summary>Tagged by hand: music-id isn't asked about it again, so what was picked or typed stays.</summary>
    public bool ByHand { get; set; }

    /// <summary>What's published of the release it was tagged as: <see cref="AlbumTags.Published"/>.</summary>
    public string Published { get; set; } = "";
    /// <summary>How many releases music-id had for the disc's ID, when it was kept: with one, there's nothing to choose.</summary>
    public int Choices { get; set; }
    /// <summary>When its files were last checked again against CTDB, without the disc.</summary>
    public DateTimeOffset? CheckedAgain { get; set; }

    /// <summary>The same disc, for changing some of what's known of it.</summary>
    internal DiscRecord Copy() => (DiscRecord)MemberwiseClone();

    /// <summary>The album it's a disc of, for telling which discs go together.</summary>
    [JsonIgnore]
    public string Set => DiscTotal > 1 ? $"{ReleaseMbid}|{Artist}|{Title}" : $"{DiscId}|{Folder}";

    [JsonIgnore]
    public DiscLayout Layout => new([.. Tracks.Select(t => new TrackEntry(t[0], t[1], t[2] != 0, t[3] != 0, t[4] != 0))], LeadOut);

    [JsonIgnore]
    public DiscInfo Disc => new(Layout, null, Catalog, Isrcs);

    [JsonIgnore]
    public IReadOnlyDictionary<(int Track, int Index), int> IndexPoints =>
        Indexes.Select(p => (Key: p.Key.Split('.'), p.Value)).Where(p => p.Key.Length == 2)
            .ToDictionary(p => (int.Parse(p.Key[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(p.Key[1], System.Globalization.CultureInfo.InvariantCulture)), p => p.Value);

    public static List<int[]> TracksOf(DiscLayout layout) =>
        [.. layout.Tracks.Select(t => new[] { t.Number, t.Start, t.Audio ? 1 : 0, t.PreEmphasis ? 1 : 0, t.CopyPermitted ? 1 : 0 })];
}

/// <summary>
/// The discs CD Keeper has kept, in <c>%LocalAppData%\cd-keeper\library.json</c>: what the Kept, Needs tags and Read
/// again pages list, how a disc put in again is known, and what tagging later works from. Safe to use from every line
/// at once.
/// </summary>
public sealed class Library
{
    private readonly string? path;
    private readonly Lock gate = new();
    private readonly List<DiscRecord> records;

    /// <summary>The library in that file; with none, one that's only in memory (the sample's).</summary>
    public Library(string? path, IEnumerable<DiscRecord>? records = null)
    {
        this.path = path;
        this.records = path is null ? [.. records ?? []] : Load(path);
    }

    public static string DefaultPath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "cd-keeper", "library.json");

    public event EventHandler? Changed;

    public List<DiscRecord> All
    {
        get { lock (gate) return [.. records]; }
    }

    public DiscRecord? Find(string discId)
    {
        lock (gate) return records.LastOrDefault(r => r.DiscId == discId);
    }

    /// <summary>The discs of a release kept so far, by disc number: "disc 1 of 3 kept, 2 and 3 to go".</summary>
    public List<int> DiscsOf(string releaseMbid)
    {
        lock (gate) return [.. records.Where(r => r.ReleaseMbid == releaseMbid).Select(r => r.DiscNumber).Distinct().Order()];
    }

    /// <summary>
    /// Whether a release is the rest of a set some of which is kept: another disc of it is, and this one of it isn't. The
    /// same disc is often sold on its own as well, under another name, and nothing on it says which it is; the discs kept
    /// with it do.
    /// </summary>
    public bool Completes(AlbumTags album, string discId)
    {
        if (album.DiscTotal < 2 || album.ReleaseMbid is not { } mbid) return false;
        lock (gate)
        {
            var kept = records.Where(r => r.ReleaseMbid == mbid && r.DiscId != discId).ToList();
            return kept.Count > 0 && kept.All(r => r.DiscNumber != album.DiscNumber);
        }
    }

    /// <summary>The discs of these standings, the most recently kept first: at most so many of them (0: all).</summary>
    public List<DiscRecord> Recent(int most, params DiscStanding[] standings)
    {
        lock (gate)
        {
            var recent = records.Where(r => standings.Contains(r.Standing)).OrderByDescending(r => r.When);
            return [.. most > 0 ? recent.Take(most) : recent];
        }
    }

    public int Count(DiscStanding standing)
    {
        lock (gate) return records.Count(r => r.Standing == standing);
    }

    /// <summary>The discs kept of the same album as this one, itself among them, in order.</summary>
    public List<DiscRecord> SetOf(DiscRecord record)
    {
        lock (gate) return record.DiscTotal < 2 ? [record] : [.. records.Where(r => r.Set == record.Set).OrderBy(r => r.DiscNumber)];
    }

    /// <summary>Forgets a disc: put in again, it's read again.</summary>
    public void Remove(DiscRecord record)
    {
        lock (gate)
        {
            if (!records.Remove(record)) return;
            Save();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Adds a disc, or puts it in the place of the record with the same disc ID and folder.</summary>
    public void Put(DiscRecord record)
    {
        lock (gate)
        {
            records.RemoveAll(r => r.DiscId == record.DiscId && string.Equals(r.Folder, record.Folder, StringComparison.OrdinalIgnoreCase));
            records.Add(record);
            Save();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Replace(DiscRecord old, DiscRecord updated)
    {
        lock (gate)
        {
            records.Remove(old);
            records.Add(updated);
            Save();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Save()
    {
        if (path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(records, LibraryJson.Default.ListDiscRecord));
        File.Move(path + ".new", path, overwrite: true);
    }

    private static List<DiscRecord> Load(string path)
    {
        if (!File.Exists(path)) return [];
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), LibraryJson.Default.ListDiscRecord) ?? [];
        }
        catch (JsonException)
        {
            // A damaged library isn't the albums: they're still on disk. Keep it aside and start a new one.
            File.Move(path, path + ".damaged", overwrite: true);
            return [];
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<DiscRecord>))]
internal sealed partial class LibraryJson : JsonSerializerContext;
