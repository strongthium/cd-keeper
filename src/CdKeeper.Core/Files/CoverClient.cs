using System.Net;
using System.Security.Cryptography;
using System.Text;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.Files;

/// <summary>A release's cover: the whole image (cover.jpg beside the files) and the size put inside each file.</summary>
public sealed record Cover(byte[] Whole, byte[] Embedded);

/// <summary>
/// Fetches covers from the Cover Art Archive, at the addresses music-id gives: once each, kept in the cache so tagging a
/// disc again downloads nothing. The size inside the files is the Archive's own smaller one (250, 500 or 1,200 pixels)
/// nearest the setting without going over, or the whole image when the setting is bigger.
/// </summary>
public sealed class CoverClient(HttpClient http, string cacheFolder)
{
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public async Task<Cover?> GetAsync(AlbumTags album, int size, CancellationToken cancel = default)
    {
        if (album.CoverUrl is not { } whole) return null;
        var wholeImage = await FetchAsync(whole, cancel);
        if (wholeImage is null) return null;
        var smaller = album.CoverSizes.Where(p => p.Key <= size).OrderByDescending(p => p.Key).Select(p => p.Value).FirstOrDefault();
        var embedded = size >= 2000 || smaller is null ? wholeImage : await FetchAsync(smaller, cancel) ?? wholeImage;
        return new Cover(wholeImage, embedded);
    }

    private async Task<byte[]?> FetchAsync(string url, CancellationToken cancel)
    {
        var path = Path.Combine(cacheFolder, "covers", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..24].ToLowerInvariant());
        if (File.Exists(path)) return await File.ReadAllBytesAsync(path, cancel);
        await OneAtATime.WaitAsync(cancel);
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
            OneAtATime.Release();
        }
    }
}
