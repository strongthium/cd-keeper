using System.Globalization;
using System.Reflection;

namespace Strongthium.CdKeeper.Drives;

/// <summary>What the list has for a drive: its read offset, or null when its model's drives differ; and whether it's this
/// very drive's, learned, rather than its model's.</summary>
public readonly record struct ListedOffset(int? Samples, bool Own);

/// <summary>
/// The list of drives' read offsets inside the program (<c>drive-offsets.tsv</c>). It's empty for now in what's published. A
/// private build (<c>build.ps1 -Private</c>) has a full one, made from a file on the PC that built it: it reads that file,
/// and saves the offsets drives learn into it, for the next private build to have inside. A learned offset is its
/// model's when the list has nothing for the model, and that one drive's, by its serial number, when it has.
/// </summary>
public sealed class OffsetList
{
    private const string Learned = "learned";

    /// <summary>The makers whose drives are listed under another name than they give.</summary>
    private static readonly (string Drive, string Listed)[] Makers =
        [("HL-DT-ST", "LG Electronics"), ("MATSHITA", "Panasonic"), ("JLMS", "Lite-ON")];

    private readonly Lock gate = new();
    private readonly string? file;
    private List<string> lines;
    // By model, and by model and serial number for one drive's own.
    private Dictionary<string, (int? Samples, bool Learned)> offsets;

    /// <param name="text">The list, a line a drive.</param>
    /// <param name="file">Where learned offsets are saved, and read from instead once it's there; null: they aren't.</param>
    public OffsetList(string text, string? file = null)
    {
        this.file = file;
        lines = Lines(text);
        if (file is not null && File.Exists(file))
        {
            try
            {
                lines = Lines(File.ReadAllText(file));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The one inside the program is as it was when it was built.
            }
        }
        offsets = Read(lines);
    }

    /// <summary>The list inside the program.</summary>
    public static OffsetList BuiltIn => builtIn.Value;

    private static readonly Lazy<OffsetList> builtIn = new(() =>
    {
        using var stream = typeof(OffsetList).Assembly.GetManifestResourceStream("drive-offsets.tsv")!;
        using var reader = new StreamReader(stream);
        return new OffsetList(reader.ReadToEnd(), PrivateFile);
    });

    /// <summary>The file a private build's list was made from; null in any other build.</summary>
    public static string? PrivateFile { get; } =
#if PRIVATE_BUILD
        typeof(OffsetList).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "PrivateDriveOffsets")?.Value;
#else
        null;
#endif

    public int Count
    {
        get { lock (gate) return offsets.Count; }
    }

    /// <summary>Looks a drive up by the name it gives ("HL-DT-ST DVDRAM GH24NSC0") and its serial number; null when the
    /// list doesn't have it.</summary>
    public ListedOffset? Find(string name, string? serial)
    {
        var key = Key(name);
        lock (gate)
        {
            if (serial is { Length: > 0 } && offsets.TryGetValue(key + "\t" + serial, out var own)) return new ListedOffset(own.Samples, true);
            return offsets.TryGetValue(key, out var model) ? new ListedOffset(model.Samples, false) : null;
        }
    }

    /// <summary>Saves what a drive learned, in a private build.</summary>
    public void Save(string name, string? serial, int samples) => Change((key, now) =>
    {
        now.RemoveAll(l => IsLearned(l, key, serial));
        var line = $"{key}\t{samples.ToString("+0;-0;0", CultureInfo.InvariantCulture)}\t{Learned}";
        if (!Read(now).ContainsKey(key)) now.Add(line);
        else if (serial is { Length: > 0 }) now.Add($"{line}\t{serial}");
    }, name);

    /// <summary>Takes out what a drive learned, so it learns again: its own line, or its model's when that was learned.</summary>
    public void Forget(string name, string? serial) => Change((key, now) => now.RemoveAll(l => IsLearned(l, key, serial) || IsLearned(l, key, null)), name);

    private void Change(Action<string, List<string>> change, string name)
    {
        if (file is null) return;
        lock (gate)
        {
            try
            {
                // As the file is now: it may have been made again since the program started.
                var now = File.Exists(file) ? Lines(File.ReadAllText(file)) : [.. lines];
                var before = now.Count;
                change(Key(name), now);
                if (now.SequenceEqual(lines) && now.Count == before) return;
                var fresh = file + ".new";
                File.WriteAllText(fresh, string.Join('\n', now) + "\n");
                File.Move(fresh, file, overwrite: true);
                lines = now;
                offsets = Read(now);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The drive's own settings have it all the same.
            }
        }
    }

    private static bool IsLearned(string line, string key, string? serial)
    {
        var parts = line.Split('\t');
        return parts.Length >= 3 && parts[2] == Learned && parts[0].Equals(key, StringComparison.OrdinalIgnoreCase)
            && (parts.Length > 3 ? parts[3] : null) == serial;
    }

    /// <summary>A drive's name as the list has it: its spaces single, and its maker as listed.</summary>
    private static string Key(string name)
    {
        var key = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        foreach (var (drive, listed) in Makers)
            if (key.StartsWith(drive + " ", StringComparison.OrdinalIgnoreCase)) key = listed + key[drive.Length..];
        return key;
    }

    private static List<string> Lines(string text) => [.. text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0)];

    private static Dictionary<string, (int? Samples, bool Learned)> Read(List<string> lines)
    {
        var read = new Dictionary<string, (int?, bool)>(lines.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var parts = line.Split('\t');
            if (line.StartsWith('#') || parts.Length < 2) continue;
            int? samples = null;
            if (parts[1] != "purged")
            {
                if (!int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)) continue;
                samples = number;
            }
            read[parts.Length > 3 ? parts[0] + "\t" + parts[3] : parts[0]] = (samples, parts.Length > 2);
        }
        return read;
    }
}
