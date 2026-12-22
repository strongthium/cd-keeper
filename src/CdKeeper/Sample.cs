using System.Net;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Line;
using Strongthium.CdKeeper.Tagging;

namespace Strongthium.CdKeeper.App;

/// <summary>
/// The sample (<c>--sample</c>): made-up drives, discs, kept albums and a made-up music-id, for the README's pictures.
/// Nothing of the PC's is read, nothing is written, and nothing is asked of any server.
/// </summary>
internal static class Sample
{
    public const string MusicFolder = @"D:\Music";

    private static readonly double[] FirstAlbum = [214.4, 187.2, 243.9, 201.5, 176.3, 228.8, 195.0, 263.1, 182.7, 219.6, 240.2, 305.4];
    private static readonly double[] SummerSongs = [198.4, 223.1, 176.9, 245.0, 210.6, 189.3, 232.8, 201.2, 264.5, 187.7];

    /// <summary>The sample's settings: a made-up music folder, F:'s read offset learned already, and G:'s with one disc of three.</summary>
    public static Settings MadeUpSettings() => new()
    {
        MusicFolder = MusicFolder,
        Drives =
        {
            [Settings.DriveKey("Strongthium Sample Drive", "0001")] = new DriveSettings { ReadOffset = 6, OffsetSource = OffsetSource.Learned },
            [Settings.DriveKey("Strongthium Sample Drive", "0002")] = new DriveSettings { KeyDiscs = [new KeyDisc { DiscId = "sample", Offsets = [6] }] },
        },
    };

    public static List<ICdDrive> Drives()
    {
        var titles = new Dictionary<int, string> { [0] = "First Album" };
        for (var i = 1; i <= FirstAlbum.Length; i++) titles[i] = FirstNames[i - 1];
        var disc = new FakeDisc(FakeDisc.OfLengths(FirstAlbum).Layout)
        {
            CdTextPacks = CdText.Write(titles, new Dictionary<int, string> { [0] = "Ada Band" }, FirstAlbum.Length),
            Catalog = "0123456789012",
        };
        var withDisc = new FakeDrive("F:", "Strongthium Sample Drive", "0001");
        withDisc.Insert(disc);
        return [withDisc, new FakeDrive("G:", "Strongthium Sample Drive", "0002")];
    }

    /// <summary>Discs on their way: one being read in F:, one read and ejected from G: and being written, and the last
    /// few kept; newest first, as the line lists them.</summary>
    public static List<DiscJob> Jobs(IReadOnlyList<ICdDrive> drives, Library library)
    {
        var (f, g) = (drives[0], drives[1]);
        var kept = library.All;
        DiscJob Done(ICdDrive drive, string title, int disc = 1)
        {
            var record = kept.First(r => r.Title == title && r.DiscNumber == disc);
            return DiscJob.Shown(drive, record.When.AddMinutes(-5), Stage.Done, record.Title, record.Artist, record.Result, 1, record: record);
        }
        return
        [
            DiscJob.Shown(f, Now.AddMinutes(-3), Stage.Reading, "First Album", "Ada Band", "Reading", 0.62, 14.6, DiscReading.Read(f), expected: FirstExpected()),
            DiscJob.Shown(g, Now.AddMinutes(-8), Stage.Writing, "Harbour Songs", "Bea Singer", "Writing the files", expected: new AlbumTags
            {
                Title = "Harbour Songs", Artists = [new Credit("Bea Singer")], Tracks = [], Date = "2001-09-10", Country = "US", Label = "Bea Records", Catalog = "BEA-011",
                Media = "CD", CoverUrl = "sample", Identified = true,
            }),
            Done(f, "Unknown album 4f7a2c1e"),
            Done(g, "Summer Songs"),
            Done(f, "Old Favourites"),
            Done(g, "Live at the Hall", 2),
            Done(f, "Live at the Hall", 1),
        ];
    }

    /// <summary>What the made-up music-id says of the disc being read.</summary>
    private static AlbumTags FirstExpected() => new()
    {
        Title = "First Album",
        Artists = [new Credit("Ada Band")],
        Tracks = [.. FirstAlbum.Select((s, i) => new TrackTags(i + 1, FirstNames[i], [new Credit("Ada Band")]) { Length = (int)(s * 1000) - 1300 + i * 210 })],
        Date = "1997-03-17",
        Country = "GB",
        Label = "Ada Records",
        Catalog = "ADA-001",
        Barcode = "5012345678924",
        Media = "CD",
        CoverUrl = "sample",
        Identified = true,
    };

    private static readonly string[] FirstNames =
        ["Morning Post", "Two Rivers", "Glass Houses", "The Lamplighter", "Slow Bicycle", "North of Here", "Tin Roof", "A Letter Home", "Copper Sky", "Half the Moon", "Winter Coat", "Last Orders"];

    /// <summary>A made-up cover for a made-up album: coloured shapes and its name. None without a title, or for the ones the
    /// sample says have none.</summary>
    public static CoverSource? Cover(string? title) => title is null || title.EndsWith("(Deluxe)", StringComparison.Ordinal) ? null : new CoverSource("sample|" + title, () => Task.FromResult<ImageSource?>(Draw(title)));

    private static DrawingImage Draw(string title)
    {
        var random = new Random(title.Aggregate(17, (h, c) => h * 31 + c));
        Color Tint(double lightness)
        {
            var hue = random.NextDouble() * Math.PI * 2;
            byte Part(double shift) => (byte)(255 * Math.Clamp(lightness + 0.22 * Math.Cos(hue + shift), 0, 1));
            return Color.FromRgb(Part(0), Part(2.1), Part(4.2));
        }
        var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, 200, 200)) };
        using (var context = drawing.Open())
        {
            context.DrawRectangle(new LinearGradientBrush(Tint(0.3), Tint(0.5), 60), null, new Rect(0, 0, 200, 200));
            for (var i = 0; i < 4; i++)
            {
                var brush = new SolidColorBrush(Tint(0.65)) { Opacity = 0.45 };
                var radius = 30 + random.Next(60);
                context.DrawEllipse(brush, null, new Point(random.Next(200), random.Next(140)), radius, radius);
            }
            var text = new FormattedText(title, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 22, Brushes.White, 1) { MaxTextWidth = 176 };
            context.DrawText(text, new Point(12, 188 - text.Height));
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    /// <summary>The sample's "now": its discs are kept in the hour before it.</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 14, 5, 0, TimeSpan.Zero);

    public static Library Library()
    {
        var when = Now;
        DiscRecord Record(string title, string artist, double[] lengths, DiscStanding standing, string result, int minutesAgo, int disc = 1, int discs = 1, string? mbid = null)
        {
            var layout = FakeDisc.Seeded((uint)(title.Length + minutesAgo), lengths).Layout;
            var folder = Path.Combine(MusicFolder, artist, $"{title} (1997)", discs > 1 ? $"Disk {disc}" : "");
            return new DiscRecord
            {
                DiscId = DiscIds.MusicBrainz(layout),
                When = when.AddMinutes(-minutesAgo),
                Standing = standing,
                Title = title,
                Artist = artist,
                ReleaseMbid = mbid,
                DiscNumber = disc,
                DiscTotal = discs,
                Folder = folder,
                Files = [.. Enumerable.Range(1, lengths.Length).Select(n => Path.Combine(folder, $"{n:00} Song {n}.flac"))],
                Tracks = DiscRecord.TracksOf(layout),
                LeadOut = layout.LeadOut,
                Result = result,
                Accurate = standing != DiscStanding.ReadAgain,
                Published = mbid is null ? "" : $"1997-{1 + title.Length % 12:00}-{10 + title.Length} · GB · Ada Records ADA-0{title.Length} · barcode 50123456789{title.Length} · CD",
            };
        }
        return new Library(null,
        [
            Record("Northern Lights", "Bea Singer", [241.0, 198.5, 263.2, 187.9, 222.4, 205.1, 251.8, 176.0, 233.3], DiscStanding.Kept, "Every track matches CTDB (24).", 52, mbid: "22222222-0000-4000-8000-000000000101"),
            Record("Live at the Hall", "Ada Band", [312.4, 288.1, 401.7, 265.0, 330.9, 297.6], DiscStanding.Kept, "Every track matches CTDB (6).", 44, 1, 2, "22222222-0000-4000-8000-000000000102"),
            Record("Live at the Hall", "Ada Band", [284.2, 351.0, 299.8, 412.5, 276.3], DiscStanding.Kept, "Read twice, the same.", 37, 2, 2, "22222222-0000-4000-8000-000000000102"),
            Record("Old Favourites", "Dee Quartet", [180.2, 201.9, 176.5, 222.0, 199.1, 185.4, 210.7, 193.3], DiscStanding.ReadAgain, "2 tracks don't match CTDB: read it again.", 30, mbid: "22222222-0000-4000-8000-000000000103"),
            Record("Summer Songs", "Cy Trio", SummerSongs, DiscStanding.NeedsTags, "Every track matches CTDB (3). music-id doesn't know it yet: tagged from the disc.", 21),
            Record("Unknown album 4f7a2c1e", "Unknown artist", [205.5, 231.2, 188.0, 247.9, 199.4, 216.6, 238.1], DiscStanding.NeedsTags, "Read twice, the same. music-id doesn't know it yet: tagged from the disc.", 12),
        ]);
    }

    /// <summary>A made-up music-id: every search finds two pressings of the album searched for that fit the disc, one that
    /// doesn't, and nothing by disc ID.</summary>
    public static MusicIdClient MusicId() => new(new HttpClient(new Server()), new Uri(Settings.DefaultMusicId), null);

    private sealed class Server : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(300, cancellationToken);
            var body = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(cancellationToken);
            using var asked = JsonDocument.Parse(body);
            string json;
            if (request.RequestUri!.AbsolutePath.EndsWith("/v1/search", StringComparison.Ordinal))
            {
                var album = asked.RootElement.TryGetProperty("album", out var a) ? a.GetString() ?? "" : "";
                json = Search(album.Length > 0 ? album.Split(" - ")[0] : "Summer Songs");
            }
            else json = """{ "results": [], "licenses": { "musicbrainz": "CC0-1.0" } }""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static string Search(string album)
    {
        string Tracks(double[] lengths, double shift, int count) => string.Join(",", Enumerable.Range(0, count).Select(i =>
            $$"""{ "position": {{i + 1}}, "number": "{{i + 1}}", "title": "{{(i < SongNames.Length ? SongNames[i] : $"Song {i + 1}")}}", "length": {{(int)((i < lengths.Length ? lengths[i] : 200) * 1000 + shift)}}, "artists": [ { "name": "Cy Trio", "join": "" } ] }"""));
        string Release(string mbid, string title, string date, string country, string label, string catalog, string barcode, string media) => $$"""
            { "score": 0.97, "by": "text", "releases": [ { "mbid": "{{mbid}}", "title": "{{title}}", "artists": [ { "name": "Cy Trio", "join": "" } ],
              "date": "{{date}}", "country": "{{country}}", "status": "official", "label": "{{label}}", "catalog": "{{catalog}}", "barcode": "{{barcode}}",
              "cover": { "front": {{(title.EndsWith("(Deluxe)", StringComparison.Ordinal) ? "false" : "true")}}, "url": "https://coverartarchive.org/release/{{mbid}}/front" },
              "media": [ {{media}} ] } ] }
            """;
        var name = JsonEncodedText.Encode(album).ToString();
        var n = SummerSongs.Length;
        return $$"""
            { "results": [
              {{Release("22222222-0000-4000-8000-000000000201", name, "2004-06-14", "GB", "Ada Records", "ADA-040", "5012345678900",
                  $$"""{ "position": 1, "count": 1, "format": "CD", "tracks": {{n}}, "track_list": [ {{Tracks(SummerSongs, 300, n)}} ] }""")}},
              {{Release("22222222-0000-4000-8000-000000000202", name, "2004-07-02", "US", "Ada Records", "ADA-040US", "0012345678905",
                  $$"""{ "position": 1, "count": 1, "format": "CD", "tracks": {{n}}, "track_list": [ {{Tracks(SummerSongs, 1800, n)}} ] }""")}},
              {{Release("22222222-0000-4000-8000-000000000203", name + " (Deluxe)", "2014", "GB", "Ada Records", "ADA-140", "5012345678917",
                  $$"""{ "position": 1, "count": 2, "format": "CD", "tracks": {{n + 2}}, "track_list": [ {{Tracks(SummerSongs, 300, n + 2)}} ] }, { "position": 2, "count": 2, "format": "CD", "title": "Demos", "tracks": 4, "track_list": [ {{Tracks(SummerSongs, 0, 4)}} ] }""")}}
            ], "licenses": { "musicbrainz": "CC0-1.0" } }
            """;
    }

    private static readonly string[] SongNames =
        ["Early Light", "Harbour Road", "Paper Boats", "The Long Field", "Salt and Sun", "Late Train", "Blue Hour", "Kites", "Evening Tide", "Last of the Summer"];
}
