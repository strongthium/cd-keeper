using System.Net;
using System.Security.Cryptography;
using System.Text;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Files;

/// <summary>A release's cover: the whole image (cover.jpg beside the files) and the size put inside each file.</summary>
public sealed record Cover(byte[] Whole, byte[] Embedded)
{
    /// <summary>The release's other art, for inside each file.</summary>
    public IReadOnlyList<Art> Others { get; init; } = [];

    /// <summary>The pictures that go inside a file: the front cover, then the rest.</summary>
    internal IEnumerable<Flac.MetadataBlock> Pictures() =>
        new[] { Flac.MetadataBlock.Picture(Embedded) }.Concat(Others.Select(a => Flac.MetadataBlock.Picture(a.Image, a.Type, a.Name)));

    /// <summary>A picture of the owner's own as the cover; null when it isn't a JPEG or PNG, or is too big to go in a file.</summary>
    public static Cover? Of(byte[] image) => CoverClient.Usable(image) ? new Cover(image, image) : null;
}

/// <summary>A picture that isn't the front cover: FLAC's number for what it shows (4 the back, 5 a page of the booklet, 6
/// the disc, 0 anything else), and its name.</summary>
public sealed record Art(int Type, string Name, byte[] Image);

/// <summary>
/// Fetches covers from the Cover Art Archive, at the addresses music-id gives: once each, kept in the cache so tagging a
/// disc again downloads nothing. The size inside the files is the Archive's own smaller one (250, 500 or 1,200 pixels)
/// nearest the setting without going over, or the whole image when the setting is bigger.
/// </summary>
public sealed class CoverClient(HttpClient http, string cacheFolder)
{
    private static readonly SemaphoreSlim AFew = new(4, 4);

    /// <summary>The most of a release's other art that goes in each file: a long booklet's pages, in every song, add up.</summary>
    public const int MostArt = 16, MostArtBytes = 8 << 20;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>The album's cover, and with <paramref name="others"/> the rest of its release's art; null when it has no
    /// front cover.</summary>
    public async Task<Cover?> GetAsync(AlbumTags album, int size, CancellationToken cancel = default, bool others = false)
    {
        var rest = others && album.CoverUrl is not null && album.ReleaseMbid is { } mbid ? OthersAsync(mbid, size, cancel) : null;
        if (await FrontAsync(album, size, cancel) is not { } cover) return null;
        return rest is null ? cover : cover with { Others = await rest };
    }

    private async Task<Cover?> FrontAsync(AlbumTags album, int size, CancellationToken cancel)
    {
        if (album.CoverUrl is not { } whole) return null;
        var wholeImage = await FetchAsync(whole, cancel);
        if (wholeImage is null) return null;
        // The biggest that isn't over the setting; the next one down when it can't be had; the whole image only when none can.
        byte[]? embedded = null;
        if (size < 2000)
            foreach (var smaller in album.CoverSizes.Where(p => p.Key <= size).OrderByDescending(p => p.Key))
                if ((embedded = await FetchAsync(smaller.Value, cancel)) is not null) break;
        embedded ??= wholeImage;
        if (!Usable(embedded)) return null;
        return new Cover(wholeImage, embedded);
    }

    /// <summary>A small front cover, to show beside an album in a list; null when there's none to be had.</summary>
    public Task<byte[]?> SmallAsync(string? url, IReadOnlyDictionary<int, string> sizes, CancellationToken cancel = default) =>
        (sizes.OrderBy(p => p.Key).Select(p => p.Value).FirstOrDefault() ?? url) is { } address ? FetchAsync(address, cancel) : Task.FromResult<byte[]?>(null);

    /// <summary>
    /// A release's art other than its front cover, from the Cover Art Archive's list of it: the back, the booklet's pages,
    /// the disc and the rest, each at the Archive's own size nearest the setting without going over. None when the
    /// Archive has none, or can't be reached.
    /// </summary>
    public async Task<IReadOnlyList<Art>> OthersAsync(string releaseMbid, int size, CancellationToken cancel = default)
    {
        if (!Guid.TryParse(releaseMbid, out _)) return [];
        var wanted = new List<(int Type, string Name, string Url)>();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(Timeout);
            using var response = await http.GetAsync($"https://coverartarchive.org/release/{releaseMbid}", timeout.Token);
            if (!response.IsSuccessStatusCode) return [];
            using var list = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            wanted = Listed(list.RootElement, size);
        }
        catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException || (exception is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            return [];
        }
        var images = await Task.WhenAll(wanted.Select(w => FetchAsync(w.Url, cancel)));
        var art = new List<Art>();
        var room = MostArtBytes;
        for (var i = 0; i < wanted.Count; i++)
        {
            if (images[i] is not { } image || image.Length > room) continue;
            room -= image.Length;
            art.Add(new Art(wanted[i].Type, wanted[i].Name, image));
        }
        return art;
    }

    /// <summary>The Archive's list of a release's art: what each picture shows, and its address. Front covers, and scans
    /// before they were tidied up, are left out.</summary>
    internal static List<(int Type, string Name, string Url)> Listed(System.Text.Json.JsonElement list, int size)
    {
        var found = new List<(int, string, string)>();
        if (list.ValueKind != System.Text.Json.JsonValueKind.Object || !list.TryGetProperty("images", out var images)) return found;
        var counts = new Dictionary<string, int>();
        foreach (var image in images.EnumerateArray())
        {
            if (image.TryGetProperty("front", out var front) && front.ValueKind == System.Text.Json.JsonValueKind.True) continue;
            var types = image.TryGetProperty("types", out var t) ? t.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : [];
            if (types.Contains("Front") || types.Contains("Raw/Unedited")) continue;
            var (type, name) = types.Contains("Back") ? (4, "Back") : types.Contains("Booklet") ? (5, "Booklet") : types.Contains("Medium") ? (6, "Disc") : (0, types.FirstOrDefault() ?? "Other");
            string? url = null;
            if (image.TryGetProperty("thumbnails", out var smaller))
                foreach (var width in new[] { 1200, 500, 250 })
                    if (url is null && width <= Math.Max(size, 250) && smaller.TryGetProperty(width.ToString(System.Globalization.CultureInfo.InvariantCulture), out var u)) url = u.GetString();
            url ??= image.TryGetProperty("image", out var whole) ? whole.GetString() : null;
            // The Archive writes its addresses with http, and answers them with https too.
            if (url is null || !Uri.TryCreate(url.Replace("http://", "https://", StringComparison.Ordinal), UriKind.Absolute, out var address) || address.Host != "coverartarchive.org") continue;
            counts[name] = counts.GetValueOrDefault(name) + 1;
            found.Add((type, counts[name] == 1 ? name : $"{name} {counts[name]}", address.AbsoluteUri));
            if (found.Count == MostArt) break;
        }
        return found;
    }

    /// <summary>Whether an image can go in a FLAC file: a JPEG or PNG, under the 16 MB a file's block holds.</summary>
    internal static bool Usable(byte[] image) => image.Length is > 0 and < 16_000_000 && Flac.ImageInfo.Of(image).Mime is "image/jpeg" or "image/png";

    private async Task<byte[]?> FetchAsync(string url, CancellationToken cancel)
    {
        var path = Path.Combine(cacheFolder, "covers", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..24].ToLowerInvariant());
        if (File.Exists(path)) return await File.ReadAllBytesAsync(path, cancel);
        await AFew.WaitAsync(cancel);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(Timeout);
            using var response = await http.GetAsync(url, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotFound || !response.IsSuccessStatusCode) return null;
            var image = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            if (Flac.ImageInfo.Of(image).Mime is not ("image/jpeg" or "image/png")) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path + ".new", image, cancel);
            File.Move(path + ".new", path, overwrite: true);
            return image;
        }
        catch (Exception exception) when (exception is HttpRequestException || (exception is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            return null;
        }
        finally
        {
            AFew.Release();
        }
    }
}
