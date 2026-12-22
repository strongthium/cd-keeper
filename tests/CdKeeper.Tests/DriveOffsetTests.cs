using Strongthium.CdKeeper.Drives;
using Strongthium.CdKeeper.Line;

namespace Strongthium.CdKeeper.Tests;

/// <summary>Drives' read offsets: the list of drives (a made-up one), and learning one from three discs.</summary>
public sealed class DriveOffsetTests : IDisposable
{
    internal const string Unlisted = "Strongthium Test Drive", Purged = "Strongthium Varied Drive", Listed = "Strongthium Listed Drive";

    internal const string List = "# A made-up list\nStrongthium Listed Drive\t+6\nStrongthium Varied Drive\tpurged\n"
        + "LG Electronics TEST-1\t-24\nPanasonic TEST-2\t+102\nLite-ON TEST-3\t0\nBroken Drive\tsix\nNo offset\n";

    private readonly OffsetList list = new(List);
    private readonly string folder = WorkFolder.Make("offsets");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Theory]
    [InlineData("Strongthium Listed Drive", 6)]
    [InlineData("strongthium    listed drive ", 6)]
    [InlineData("HL-DT-ST TEST-1", -24)]
    [InlineData("MATSHITA TEST-2", 102)]
    [InlineData("JLMS TEST-3", 0)]
    [InlineData("Strongthium Varied Drive", null)]
    public void A_drive_is_found_by_the_name_it_gives(string name, int? offset) =>
        Assert.Equal(new ListedOffset(offset, false), list.Find(name, "0001"));

    [Fact]
    public void A_drive_the_list_hasnt_and_a_line_that_isnt_one_give_nothing()
    {
        Assert.Equal(5, list.Count);
        Assert.Null(list.Find(Unlisted, "0001"));
        Assert.Null(list.Find("Broken Drive", null));
        Assert.Null(list.Find("", null));
    }

    [Fact]
    public void The_list_thats_published_is_empty()
    {
        // For now: AccurateRip hasn't agreed to its list being passed on. The full one is only for private builds.
        Assert.Equal(0, OffsetList.BuiltIn.Count);
        Assert.Null(OffsetList.PrivateFile);
    }

    [Theory]
    [InlineData(Unlisted, OffsetSource.NotKnown)]
    [InlineData(Purged, OffsetSource.Purged)]
    public void Three_different_discs_have_to_agree(string name, OffsetSource before)
    {
        var own = new DriveSettings();
        DriveOffset Now() => DriveOffsets.Of(list, name, "0001", own);
        bool Learn(string disc, params int[] offsets) => DriveOffsets.Learn(list, name, "0001", own, disc, offsets);
        Assert.Equal(new DriveOffset(before, null, 0, 0), DriveOffsets.Of(list, name, "0001", null));
        Learn("one", 700);
        Assert.Equal(new DriveOffset(before, null, 700, 1), Now());
        // The same disc again isn't a second one.
        Learn("one", 700);
        Assert.Equal(1, Now().Discs);
        // One of another pressing doesn't agree, and doesn't spoil it.
        Learn("two", 712);
        Learn("three", 688, 700);
        Assert.Equal(new DriveOffset(before, null, 700, 2), Now());
        Learn("four", 700);
        Assert.Equal(new DriveOffset(OffsetSource.Learned, 700, 700, 0), Now());
        // Settled: another pressing after that changes nothing.
        Assert.False(Learn("five", 712));
    }

    [Fact]
    public void Two_offsets_three_discs_agree_on_are_told_apart_by_the_next()
    {
        var own = new DriveSettings();
        foreach (var disc in new[] { "one", "two", "three" }) DriveOffsets.Learn(list, Unlisted, null, own, disc, [6, 18]);
        Assert.False(DriveOffsets.Of(list, Unlisted, null, own).Known);
        DriveOffsets.Learn(list, Unlisted, null, own, "four", [18]);
        Assert.Equal(18, DriveOffsets.Of(list, Unlisted, null, own).Samples);
    }

    [Fact]
    public void The_list_is_overruled_only_by_three_discs_in_a_row()
    {
        var own = new DriveSettings();
        DriveOffset After(string disc, int offset)
        {
            DriveOffsets.Learn(list, Listed, "0001", own, disc, [offset]);
            return DriveOffsets.Of(list, Listed, "0001", own);
        }
        var listed = new DriveOffset(OffsetSource.Listed, 6, 6, 0);
        Assert.Equal(listed, After("one", 18));
        Assert.Equal(listed, After("two", 18));
        Assert.Equal(listed, After("three", 6));
        Assert.Equal(listed, After("four", 18));
        Assert.Equal(listed, After("five", 18));
        Assert.Equal(new DriveOffset(OffsetSource.Learned, 18, 18, 0), After("six", 18));
    }

    [Fact]
    public void A_typed_offset_stays_until_its_blanked()
    {
        var store = new SettingsStore(new Settings(), null, list);
        var drive = new FakeDrive("F:", Listed, "0001");
        store.SetReadOffset(drive, 30);
        foreach (var disc in new[] { "one", "two", "three" }) store.LearnOffset(drive, disc, [6]);
        Assert.Equal(new DriveOffset(OffsetSource.Typed, 30, 30, 0), store.Offset(drive));
        store.SetReadOffset(drive, null);
        Assert.Equal(new DriveOffset(OffsetSource.Listed, 6, 6, 0), store.Offset(drive));
    }

    [Fact]
    public void An_offset_an_earlier_version_found_with_one_disc_is_read_with_and_learned_again()
    {
        var own = new DriveSettings { ReadOffset = 700 };
        Assert.Equal(new DriveOffset(OffsetSource.Purged, null, 700, 0), DriveOffsets.Of(list, Purged, "0001", own));
        // The same as the list's, it's the list's.
        Assert.Equal(OffsetSource.Listed, DriveOffsets.Of(list, Listed, "0001", new DriveSettings { ReadOffset = 6 }).Source);
        Assert.Equal(new DriveOffset(OffsetSource.NotKnown, null, 30, 0), DriveOffsets.Of(list, Listed, "0001", new DriveSettings { ReadOffset = 30 }));
    }

    // ---- A private build's list ----

    private static void Teach(SettingsStore store, FakeDrive drive, int offset)
    {
        foreach (var disc in new[] { "one", "two", "three" }) store.LearnOffset(drive, disc, [offset]);
    }

    [Fact]
    public void A_private_builds_drives_learn_into_its_list()
    {
        var file = Path.Combine(folder, "drive-offsets.tsv");
        File.WriteAllText(file, List);
        var store = new SettingsStore(new Settings(), null, new OffsetList("", file));
        Teach(store, new FakeDrive("F:", Unlisted, "0001"), 30);
        Teach(store, new FakeDrive("G:", Purged, "0002"), 700);
        Assert.Equal(List + "Strongthium Test Drive\t+30\tlearned\nStrongthium Varied Drive\t+700\tlearned\t0002\n", File.ReadAllText(file));

        // The next build has it inside, with nothing in the settings: a new model's offset is its model's, and one of a
        // model whose drives differ is that one drive's.
        var next = new OffsetList(File.ReadAllText(file));
        DriveOffset Of(string name, string serial) => DriveOffsets.Of(next, name, serial, null);
        Assert.Equal(new DriveOffset(OffsetSource.Listed, 30, 30, 0), Of(Unlisted, "0009"));
        Assert.Equal(new DriveOffset(OffsetSource.Learned, 700, 700, 0), Of(Purged, "0002"));
        Assert.Equal(new DriveOffset(OffsetSource.Purged, null, 0, 0), Of(Purged, "0009"));
    }

    [Fact]
    public void A_learned_offset_blanked_goes_from_the_list_too_and_the_lists_own_stay()
    {
        var file = Path.Combine(folder, "drive-offsets.tsv");
        File.WriteAllText(file, List);
        var store = new SettingsStore(new Settings(), null, new OffsetList("", file));
        var (unlisted, varied, listed) = (new FakeDrive("F:", Unlisted, "0001"), new FakeDrive("G:", Purged, "0002"), new FakeDrive("H:", Listed, "0003"));
        Teach(store, unlisted, 30);
        Teach(store, varied, 700);
        Teach(store, listed, 18);
        Assert.Equal(18, store.Offset(listed).Samples);
        foreach (var drive in new[] { unlisted, varied, listed }) store.SetReadOffset(drive, null);
        Assert.Equal(List, File.ReadAllText(file));
        Assert.Equal([OffsetSource.NotKnown, OffsetSource.Purged, OffsetSource.Listed], new[] { unlisted, varied, listed }.Select(d => store.Offset(d).Source));
    }

    [Fact]
    public void A_list_that_cant_be_saved_leaves_the_drives_settings_with_what_it_learned()
    {
        var file = Path.Combine(folder, "drive-offsets.tsv");
        File.WriteAllText(file, List);
        var store = new SettingsStore(new Settings(), null, new OffsetList(List, file));
        var drive = new FakeDrive("F:", Unlisted, "0001");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None)) Teach(store, drive, 30);
        Assert.Equal(List, File.ReadAllText(file));
        Assert.Equal(new DriveOffset(OffsetSource.Learned, 30, 30, 0), store.Offset(drive));
    }
}
