using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.Checking;

/// <summary>A set of reads CTDB keeps for a disc: how many people's agreed, and the CRCs of the disc and each audio
/// track.</summary>
public sealed record CtdbEntry(long Id, int Confidence, uint Crc, IReadOnlyList<uint> TrackCrcs, bool HasParity);

/// <summary>What asking CTDB about a disc came to.</summary>
public enum CtdbAnswer
{
    /// <summary>CTDB has reads of the disc.</summary>
    Found,
    /// <summary>CTDB has none: the disc is read securely instead.</summary>
    NotInDatabase,
    /// <summary>CTDB couldn't be asked (no answer, a refusal, or CD Keeper backing off after one): read securely.</summary>
    Unavailable,
}

public sealed record CtdbLookup(CtdbAnswer Answer, IReadOnlyList<CtdbEntry> Entries, string? Problem = null, bool FromCache = false);

/// <summary>
/// The CUETools database (CTDB): the table of contents it's asked by, and the answer it gives. Its database is public
/// domain. CD Keeper only asks it; it sends nothing but the disc's table of contents.
/// </summary>
public static class Ctdb
{
    public const string LookupAddress = "https://db.cue.tools/lookup2.php";

    /// <summary>
    /// The table of contents as CTDB takes it: each track's start in sectors from the first track's (no lead-in), a data
    /// track's with a minus sign, then the lead-out, separated by colons.
    /// </summary>
    public static string Toc(DiscLayout layout) =>
        string.Join(':', layout.Tracks.Select(t => (t.Data ? "-" : "") + t.Start.ToString(CultureInfo.InvariantCulture)).Append(layout.LeadOut.ToString(CultureInfo.InvariantCulture)));

    public static Uri LookupUri(DiscLayout layout) => new($"{LookupAddress}?version=3&ctdb=1&fuzzy=1&toc={Toc(layout)}");

    /// <summary>Where CTDB keeps an entry's repair data.</summary>
    public static Uri RepairUri(long id) => new(string.Create(CultureInfo.InvariantCulture, $"http://p.cuetools.net/{id}"));

    /// <summary>The entries of CTDB's answer for a disc of <paramref name="audioTracks"/> audio tracks; entries with
    /// another number of track CRCs are left out.</summary>
    public static List<CtdbEntry> Read(string xml, int audioTracks)
    {
        var entries = new List<CtdbEntry>();
        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException)
        {
            return entries;
        }
        foreach (var entry in document.Root?.Elements().Where(e => e.Name.LocalName == "entry") ?? [])
        {
            if (!uint.TryParse((string?)entry.Attribute("crc32"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var crc)) continue;
            var tracks = ((string?)entry.Attribute("trackcrcs") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var trackCrcs = new List<uint>();
            foreach (var text in tracks)
                if (uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)) trackCrcs.Add(value);
            if (trackCrcs.Count != audioTracks || trackCrcs.Count != tracks.Length) continue;
            _ = long.TryParse((string?)entry.Attribute("id"), CultureInfo.InvariantCulture, out var id);
            _ = int.TryParse((string?)entry.Attribute("confidence"), CultureInfo.InvariantCulture, out var confidence);
            if (confidence <= 0) continue;
            entries.Add(new CtdbEntry(id, confidence, crc, trackCrcs, entry.Attribute("hasparity") is not null));
        }
        return entries;
    }
}

/// <summary>
/// Asks CTDB, gently: one request at a time from every drive together, at least two seconds apart, ten seconds to
/// answer, and none for an hour after a refusal or no answer. Each answer is saved, so a disc is asked about once; a
/// disc CTDB doesn't have is asked about again after a day, in case someone has sent it since.
/// </summary>
public sealed class CtdbClient(HttpClient http, string cacheFolder)
{
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private static DateTime lastAsked = DateTime.MinValue;
    private static DateTime backOffUntil = DateTime.MinValue;

    public static TimeSpan Apart { get; set; } = TimeSpan.FromSeconds(2);
    public static TimeSpan BackOff { get; set; } = TimeSpan.FromHours(1);
    public static TimeSpan AskAgainUnknown { get; set; } = TimeSpan.FromDays(1);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Forgets a back-off, for the tests.</summary>
    internal static void Reset()
    {
        lastAsked = DateTime.MinValue;
        backOffUntil = DateTime.MinValue;
    }

    public async Task<CtdbLookup> LookupAsync(DiscLayout layout, CancellationToken cancel = default)
    {
        var audioTracks = layout.AudioTracks.Count();
        var toc = Ctdb.Toc(layout);
        var cached = CachePath(toc);
        if (File.Exists(cached))
        {
            var entries = Ctdb.Read(await File.ReadAllTextAsync(cached, cancel), audioTracks);
            if (entries.Count > 0) return new CtdbLookup(CtdbAnswer.Found, entries, FromCache: true);
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(cached) < AskAgainUnknown) return new CtdbLookup(CtdbAnswer.NotInDatabase, entries, FromCache: true);
        }

        await OneAtATime.WaitAsync(cancel);
        try
        {
            if (DateTime.UtcNow < backOffUntil)
                return new CtdbLookup(CtdbAnswer.Unavailable, [], $"CTDB didn't answer a while ago, so it isn't asked again until {backOffUntil.ToLocalTime():HH:mm}.");
            var wait = lastAsked + Apart - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel);
            lastAsked = DateTime.UtcNow;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(Timeout);
            HttpResponseMessage response;
            try
            {
                response = await http.GetAsync(Ctdb.LookupUri(layout), timeout.Token);
            }
            catch (Exception exception) when (exception is HttpRequestException || (exception is OperationCanceledException && !cancel.IsCancellationRequested))
            {
                backOffUntil = DateTime.UtcNow + BackOff;
                return new CtdbLookup(CtdbAnswer.Unavailable, [], exception is OperationCanceledException ? "CTDB didn't answer within 10 seconds." : $"CTDB couldn't be reached: {exception.Message}");
            }
            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    await SaveAsync(cached, "<ctdb />", cancel);
                    return new CtdbLookup(CtdbAnswer.NotInDatabase, []);
                }
                if (!response.IsSuccessStatusCode)
                {
                    backOffUntil = DateTime.UtcNow + BackOff;
                    return new CtdbLookup(CtdbAnswer.Unavailable, [], $"CTDB answered {(int)response.StatusCode} {response.ReasonPhrase}.");
                }
                var xml = await response.Content.ReadAsStringAsync(timeout.Token);
                var entries = Ctdb.Read(xml, audioTracks);
                await SaveAsync(cached, xml, cancel);
                return new CtdbLookup(entries.Count > 0 ? CtdbAnswer.Found : CtdbAnswer.NotInDatabase, entries);
            }
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    /// <summary>
    /// CTDB's repair data for one of its entries, about 190 or 380 KB, asked for only when a track doesn't match; null when
    /// it can't be had. It comes over plain HTTP, as CTDB serves it no other way, so it's never taken at its word: a repair
    /// is kept only when the track's CRC is then the one CTDB gave over HTTPS.
    /// </summary>
    public async Task<byte[]?> RepairDataAsync(CtdbEntry entry, CancellationToken cancel = default)
    {
        var cached = Path.Combine(cacheFolder, "ctdb", $"{entry.Id}.repair");
        if (File.Exists(cached) && await File.ReadAllBytesAsync(cached, cancel) is { } kept && CtdbRepair.Checks(kept.Length) > 0) return kept;
        await OneAtATime.WaitAsync(cancel);
        try
        {
            if (DateTime.UtcNow < backOffUntil) return null;
            var wait = lastAsked + Apart - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel);
            lastAsked = DateTime.UtcNow;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(3 * Timeout);
            using var response = await http.GetAsync(Ctdb.RepairUri(entry.Id), timeout.Token);
            if (!response.IsSuccessStatusCode) return null;
            var data = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            if (CtdbRepair.Checks(data.Length) == 0) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
            await File.WriteAllBytesAsync(cached + ".new", data, cancel);
            File.Move(cached + ".new", cached, overwrite: true);
            return data;
        }
        catch (Exception exception) when (exception is HttpRequestException || (exception is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            return null;
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private string CachePath(string toc) =>
        Path.Combine(cacheFolder, "ctdb", Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(toc)))[..24].ToLowerInvariant() + ".xml");

    private static async Task SaveAsync(string path, string text, CancellationToken cancel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path + ".new", text, cancel);
        File.Move(path + ".new", path, overwrite: true);
    }
}
