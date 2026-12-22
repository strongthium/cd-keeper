using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Strongthium.CdKeeper.Files;
using Strongthium.CdKeeper.Line;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.App;

/// <summary>A cover to show beside an album: what it is, so it's fetched once, and how to get it.</summary>
public sealed record CoverSource(string Key, Func<Task<ImageSource?>> Load)
{
    private static readonly ConcurrentDictionary<string, ImageSource> Loaded = new();

    /// <summary>The cover, if it's been shown before.</summary>
    public ImageSource? Ready => Loaded.GetValueOrDefault(Key);

    public async Task<ImageSource?> GetAsync()
    {
        if (Ready is { } ready) return ready;
        if (await Load() is not { } image) return null;
        // A few hundred small covers; a longer evening's browsing starts afresh.
        if (Loaded.Count > 400) Loaded.Clear();
        return Loaded[Key] = image;
    }
}

/// <summary>Where the window's covers come from: a kept album's folder, or the Cover Art Archive for a release in a list.</summary>
public static class Covers
{
    /// <summary>A kept album's own cover, from its folder.</summary>
    public static CoverSource? Of(DiscRecord? record)
    {
        if (record is null) return null;
        if (Program.Sample) return Sample.Cover(record.Standing == DiscStanding.NeedsTags ? null : record.Title);
        try
        {
            if (!Directory.Exists(record.Folder) || Directory.GetFiles(record.Folder, "cover.*").FirstOrDefault() is not { } file) return null;
            return new CoverSource($"{file}|{File.GetLastWriteTimeUtc(file).Ticks}", () => Task.Run(() =>
            {
                try
                {
                    return Decode(File.ReadAllBytes(file));
                }
                catch (IOException)
                {
                    return null;
                }
            }));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A release's cover, small, from the Cover Art Archive; null when music-id says it has none.</summary>
    public static CoverSource? Of(AlbumTags? album)
    {
        if (album is null) return null;
        if (Program.Sample) return Sample.Cover(album.CoverUrl is null ? null : album.Title);
        if (album.CoverUrl is null || App.Keeper is not { } keeper) return null;
        var smallest = album.CoverSizes.OrderBy(p => p.Key).Select(p => p.Value).FirstOrDefault() ?? album.CoverUrl;
        return new CoverSource(smallest, async () => await keeper.SmallCoverAsync(album.CoverUrl, album.CoverSizes) is { } image ? await Task.Run(() => Decode(image)) : null);
    }

    /// <summary>The cover in the files picked or in the folder: a picture given by the owner.</summary>
    public static CoverSource Of(Cover cover) => new(Guid.NewGuid().ToString(), () => Task.Run(() => Decode(cover.Embedded)));

    private static ImageSource? Decode(byte[] image)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 480;
            bitmap.StreamSource = new MemoryStream(image);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception exception) when (exception is NotSupportedException or ArgumentException or FileFormatException or IOException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>A picture file as a cover: the whole of it beside the songs, and in each of them no bigger than the setting.
    /// Null when it isn't a picture.</summary>
    public static Cover? FromFile(string path, int size)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            var frame = BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var longest = Math.Max(frame.PixelWidth, frame.PixelHeight);
            if (Cover.Of(bytes) is not { } whole) whole = new Cover(Jpeg(frame), []);
            var embedded = longest > size ? Jpeg(new TransformedBitmap(frame, new ScaleTransform((double)size / longest, (double)size / longest))) : whole.Whole;
            return new Cover(whole.Whole, embedded);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    private static byte[] Jpeg(BitmapSource image)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }
}

/// <summary>An album's cover, square with rounded corners; a plain disc in its place until it's there, and where there's none.</summary>
public sealed class CoverView : Border
{
    public static readonly DependencyProperty CoverProperty = DependencyProperty.Register(nameof(Cover), typeof(CoverSource), typeof(CoverView),
        new PropertyMetadata(null, (view, _) => ((CoverView)view).Show()));

    private readonly TextBlock none = new() { Text = "\uE93C", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    public CoverView()
    {
        CornerRadius = new CornerRadius(4);
        BorderThickness = new Thickness(1);
        SetResourceReference(BorderBrushProperty, "CardStrokeColorDefaultBrush");
        none.SetResourceReference(TextBlock.FontFamilyProperty, "SymbolThemeFontFamily");
        none.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        Child = none;
        SizeChanged += (_, _) => none.FontSize = Math.Max(12, ActualHeight * 0.4);
        Show();
    }

    public CoverSource? Cover
    {
        get => (CoverSource?)GetValue(CoverProperty);
        set => SetValue(CoverProperty, value);
    }

    private async void Show()
    {
        var wanted = Cover;
        Put(wanted?.Ready);
        if (wanted is null || wanted.Ready is not null) return;
        var image = await wanted.GetAsync();
        if (Cover == wanted) Put(image);
    }

    private void Put(ImageSource? image)
    {
        none.Visibility = image is null ? Visibility.Visible : Visibility.Hidden;
        AutomationProperties.SetName(this, image is null ? "No cover" : "Cover");
        if (image is null) SetResourceReference(BackgroundProperty, "ControlFillColorSecondaryBrush");
        else
        {
            var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            Background = brush;
        }
    }
}

/// <summary>Lengths and places on a disc, as minutes and seconds.</summary>
public static class Times
{
    public static string Text(double seconds)
    {
        var whole = (int)Math.Round(seconds);
        return whole >= 3600 ? string.Create(CultureInfo.InvariantCulture, $"{whole / 3600}:{whole / 60 % 60:00}:{whole % 60:00}") : string.Create(CultureInfo.InvariantCulture, $"{whole / 60}:{whole % 60:00}");
    }
}
