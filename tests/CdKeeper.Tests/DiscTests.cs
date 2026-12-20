using System.Buffers.Binary;
using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.Tests;

/// <summary>What a disc says about itself: the drive's answers read (made up here, byte by byte, as MMC lays them out),
/// its CD-Text, and the IDs worked out from its table of contents.</summary>
public sealed class DiscTests
{
    /// <summary>A READ TOC format 0 answer: each track's number, control bits and start, then the lead-out.</summary>
    private static byte[] TocAnswer(params (int Number, int Control, int Start)[] entries)
    {
        var answer = new byte[4 + 8 * entries.Length];
        BinaryPrimitives.WriteUInt16BigEndian(answer, (ushort)(answer.Length - 2));
        answer[2] = (byte)entries[0].Number;
        answer[3] = (byte)entries[^2].Number;
        for (var i = 0; i < entries.Length; i++)
        {
            answer[4 + i * 8 + 1] = (byte)(0x10 | entries[i].Control);
            answer[4 + i * 8 + 2] = (byte)entries[i].Number;
            BinaryPrimitives.WriteInt32BigEndian(answer.AsSpan(4 + i * 8 + 4), entries[i].Start);
        }
        return answer;
    }

    /// <summary>Three rows of MusicBrainz's own cdtoc table (export 20261205-002220, CC0): the disc ID, freedb ID, and table
    /// of contents MusicBrainz stores for each, its starts counted from the lead-in.</summary>
    public static TheoryData<string, string, int, int[]> MusicBrainzRows => new()
    {
        { "borOdvYNUkc2SF8GrzPepad0H3M-", "0f082b02", 157005, [150, 77950] },
        { "gtWBI_F_fQFSSRt8nVChAVFaT_A-", "670d1e09", 252000, [150, 31615, 67600, 87137, 108242, 127110, 142910, 166340, 231445] },
        { "IEV_Eb5RtCtuejxOpuJYMdfixiw-", "7d0aee0b", 210070, [150, 25277, 34987, 60880, 78090, 91067, 112195, 130450, 150412, 170305, 185307] },
    };

    [Theory]
    [MemberData(nameof(MusicBrainzRows))]
    public void The_disc_ID_and_freedb_ID_are_the_ones_MusicBrainz_has(string discId, string freedb, int leadOut, int[] starts)
    {
        // The drive counts from the first track's start, 150 sectors after the lead-in's.
        var layout = new DiscLayout([.. starts.Select((start, i) => new TrackEntry(i + 1, start - Cd.LeadIn))], leadOut - Cd.LeadIn);
        Assert.Equal(discId, DiscIds.MusicBrainz(layout));
        Assert.Equal(freedb, DiscIds.Freedb(layout));
        Assert.Equal([1, starts.Length, leadOut, .. starts], DiscIds.MusicBrainzToc(layout));
    }

    [Fact]
    public void An_Enhanced_CDs_disc_ID_leaves_its_data_track_out()
    {
        var audio = new DiscLayout([new TrackEntry(1, 0), new TrackEntry(2, 15000)], 30000);
        var enhanced = new DiscLayout([new TrackEntry(1, 0), new TrackEntry(2, 15000), new TrackEntry(3, 30000 + DiscLayout.SessionGap, Audio: false)], 60000);
        Assert.Equal(DiscIds.MusicBrainz(audio), DiscIds.MusicBrainz(enhanced));
        Assert.Equal([1, 2, 30150, 150, 15150], DiscIds.MusicBrainzToc(enhanced));
        // freedb counts every track, the data one too.
        Assert.NotEqual(DiscIds.Freedb(audio), DiscIds.Freedb(enhanced));
        Assert.EndsWith("03", DiscIds.Freedb(enhanced));
    }

    [Fact]
    public void A_table_of_contents_answer_gives_the_tracks_and_lead_out()
    {
        var layout = Answers.Toc(TocAnswer((1, 0, 0), (2, 1, 15000), (3, 2, 25000), (4, 4, 41400), (0xAA, 0, 60000)))!;
        Assert.Equal(60000, layout.LeadOut);
        Assert.Equal([1, 2, 3, 4], layout.Tracks.Select(t => t.Number));
        Assert.Equal([0, 15000, 25000, 41400], layout.Tracks.Select(t => t.Start));
        Assert.True(layout.Tracks[1].PreEmphasis);
        Assert.True(layout.Tracks[2].CopyPermitted);
        Assert.True(layout.Tracks[3].Data);
        Assert.Equal(3, layout.AudioTracks.Count());
        Assert.Equal(30000, layout.AudioEnd);

        Assert.Null(Answers.Toc([0, 2, 1, 1]));
        Assert.Null(Answers.Toc(TocAnswer((1, 0, 0), (2, 0, 100))));   // no lead-out
    }

    private static byte[] SubChannel(int format, int track, string? code)
    {
        var answer = new byte[24];
        answer[4] = (byte)format;
        answer[6] = (byte)track;
        if (code is null) return answer;
        answer[8] = 0x80;
        System.Text.Encoding.ASCII.GetBytes(code).CopyTo(answer, 9);
        return answer;
    }

    [Fact]
    public void The_catalog_number_and_ISRCs_are_read_when_the_disc_has_them()
    {
        Assert.Equal("0123456789012", Answers.CatalogNumber(SubChannel(2, 0, "0123456789012")));
        Assert.Equal("GBAAA9700001", Answers.Isrc(SubChannel(3, 1, "GBAAA9700001")));
        Assert.Null(Answers.CatalogNumber(SubChannel(2, 0, null)));
        Assert.Null(Answers.CatalogNumber(SubChannel(2, 0, "0000000000000")));
        Assert.Null(Answers.Isrc(SubChannel(2, 1, "GBAAA9700001")));   // the wrong format's answer
        Assert.Null(Answers.Isrc(SubChannel(3, 1, "GB-AA97-0001")));
    }

    [Fact]
    public void The_capabilities_page_says_whether_the_drive_sends_C2_bits()
    {
        var answer = new byte[40];
        answer[8] = 0x2A;
        answer[9] = 28;
        Assert.False(Answers.C2Supported(answer));
        answer[8 + 5] = 0x10;
        Assert.True(Answers.C2Supported(answer));
        answer[8] = 0x2B;
        Assert.False(Answers.C2Supported(answer));
    }

    [Fact]
    public void CD_Text_written_as_a_disc_holds_it_is_read_back()
    {
        var titles = new Dictionary<int, string> { [0] = "First Album", [1] = "Song One", [2] = "Song Two, a title longer than one pack", [3] = "Café" };
        var artists = new Dictionary<int, string> { [0] = "Ada Band", [1] = "Ada Band", [2] = "Ada Band feat. Bea Singer", [3] = "Ada Band" };
        var packs = CdText.Write(titles, artists, 3);
        var text = CdText.Read(packs)!;
        Assert.Equal("First Album", text.Album);
        Assert.Equal("Ada Band", text.AlbumArtist);
        Assert.Equal(["Song One", "Song Two, a title longer than one pack", "Café"], text.Titles.OrderBy(p => p.Key).Select(p => p.Value));
        Assert.Equal("Ada Band feat. Bea Singer", text.Artists[2]);
        Assert.Null(text.Catalog);

        // A pack whose CRC is wrong is left out; zero CRCs, which some drives send, are taken.
        var broken = (byte[])packs.Clone();
        broken[4 + 16] ^= 0xFF;
        Assert.NotEqual("First Album", CdText.Read(broken)?.Album);
        var zeroed = (byte[])packs.Clone();
        for (var at = 4; at < zeroed.Length; at += CdText.PackBytes) zeroed[at + 16] = zeroed[at + 17] = 0;
        Assert.Equal("First Album", CdText.Read(zeroed)!.Album);

        Assert.Null(CdText.Read([0, 2, 0, 0]));
    }

    [Fact]
    public void A_tab_in_CD_Text_means_the_same_as_the_one_before()
    {
        var artists = new Dictionary<int, string> { [0] = "Ada Band", [1] = "Ada Band", [2] = "\t", [3] = "\t" };
        var text = CdText.Read(CdText.Write(new Dictionary<int, string> { [0] = "First Album" }, artists, 3))!;
        Assert.Equal(["Ada Band", "Ada Band", "Ada Band"], text.Artists.OrderBy(p => p.Key).Select(p => p.Value));
    }

    [Fact]
    public void Reading_a_disc_gives_everything_it_has_and_drops_ISRCs_a_drive_repeats()
    {
        var plain = FakeDisc.OfLengths(214, 200, 180);
        var disc = new FakeDisc(plain.Layout)
        {
            CdTextPacks = CdText.Write(new Dictionary<int, string> { [0] = "First Album", [1] = "Song One" }, new Dictionary<int, string> { [0] = "Ada Band" }, 3),
            Catalog = "0123456789012",
            Isrcs = new Dictionary<int, string> { [1] = "GBAAA9700001", [2] = "GBAAA9700009", [3] = "GBAAA9700009" },
        };
        var drive = new FakeDrive("F:");
        Assert.Null(DiscReading.Read(drive));
        drive.Insert(disc);
        var info = DiscReading.Read(drive, codes: true)!;
        Assert.Equal("First Album", info.CdText!.Album);
        Assert.Equal("0123456789012", info.Catalog);
        Assert.Equal(new Dictionary<int, string> { [1] = "GBAAA9700001" }, info.Isrcs);
        Assert.Equal(DiscIds.MusicBrainz(plain.Layout), info.DiscId);
        Assert.Equal(594, info.Seconds);
        // Without asking for the codes, which take a real drive seconds a track, only the table of contents and CD-Text.
        var quick = DiscReading.Read(drive)!;
        Assert.Null(quick.Catalog);
        Assert.Empty(quick.Isrcs);
        Assert.Equal("First Album", quick.CdText!.Album);

        drive.Insert(plain);
        info = DiscReading.Read(drive)!;
        Assert.Null(info.CdText);
        Assert.Null(info.Catalog);
        Assert.Empty(info.Isrcs);
    }
}
