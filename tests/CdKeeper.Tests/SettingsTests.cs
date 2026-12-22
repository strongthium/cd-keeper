namespace Strongthium.CdKeeper.Tests;

/// <summary>The settings file: its defaults, writing and reading it back, the protected key, and a file that can't be read.</summary>
public sealed class SettingsTests : IDisposable
{
    private readonly string folder = WorkFolder.Make("settings");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void No_file_is_the_defaults()
    {
        var settings = Settings.Load(Path.Combine(folder, "none.json"), out var problem);
        Assert.Null(problem);
        Assert.Equal("http://127.0.0.1:7845", settings.MusicIdAddress);
        Assert.True(settings.StartOnInsert);
        Assert.True(settings.EjectWhenDone);
        Assert.True(settings.CheckCtdb);
        Assert.False(settings.CheckAccurateRip);
        Assert.False(settings.IncludeVirtualDrives);
        Assert.Null(settings.MusicIdKey);
        Assert.Equal(new Uri("http://127.0.0.1:7845"), settings.MusicIdUri);
    }

    [Fact]
    public void What_is_saved_is_read_back_and_the_key_isnt_written_as_it_is()
    {
        var path = Path.Combine(folder, "cd-keeper", "settings.json");
        var settings = new Settings
        {
            MusicIdAddress = "http://192.0.2.10:7845",
            MusicFolder = @"D:\Music",
            EjectWhenDone = false,
            PreferredCountries = ["CA", "GB"],
            MusicIdKey = "test-key-0123456789",
        };
        settings.Drives[Settings.DriveKey("Strongthium Test Drive", "0001")] = new DriveSettings { ReadOffset = 6, OffsetSource = Drives.OffsetSource.Learned };
        settings.Drives["Another|"] = new DriveSettings { KeyDiscs = [new Drives.KeyDisc { DiscId = "disc", Offsets = [6, 18] }] };
        settings.Save(path);

        var text = File.ReadAllText(path);
        Assert.DoesNotContain("test-key-0123456789", text);
        Assert.Contains("\"music_id_address\": \"http://192.0.2.10:7845\"", text);
        Assert.False(File.Exists(path + ".new"));

        var back = Settings.Load(path, out var problem);
        Assert.Null(problem);
        Assert.Equal("http://192.0.2.10:7845", back.MusicIdAddress);
        Assert.Equal(@"D:\Music", back.MusicFolder);
        Assert.False(back.EjectWhenDone);
        Assert.Equal(["CA", "GB"], back.PreferredCountries);
        Assert.Equal("test-key-0123456789", back.MusicIdKey);
        Assert.Equal(6, back.Drives["Strongthium Test Drive|0001"].ReadOffset);
        Assert.Equal(Drives.OffsetSource.Learned, back.Drives["Strongthium Test Drive|0001"].OffsetSource);
        Assert.Equal([6, 18], Assert.Single(back.Drives["Another|"].KeyDiscs).Offsets);

        back.MusicIdKey = "";
        Assert.Null(back.MusicIdKeyProtected);
    }

    [Fact]
    public void A_key_another_account_protected_reads_as_none()
    {
        var settings = new Settings { MusicIdKeyProtected = Convert.ToBase64String(new byte[64]) };
        Assert.Null(settings.MusicIdKey);
        Assert.Null(new Settings { MusicIdKeyProtected = "not base64!" }.MusicIdKey);
    }

    [Fact]
    public void A_file_that_cant_be_read_gives_the_defaults_and_says_why()
    {
        var path = Path.Combine(folder, "broken.json");
        File.WriteAllText(path, "{ \"music_id_address\": ");
        var settings = Settings.Load(path, out var problem);
        Assert.Equal(Settings.DefaultMusicId, settings.MusicIdAddress);
        Assert.Contains("couldn't be read", problem);
    }

    [Theory]
    [InlineData("http://127.0.0.1:7845", true)]
    [InlineData("https://music.example.com/id/", true)]
    [InlineData("127.0.0.1:7845", false)]
    [InlineData("ftp://127.0.0.1", false)]
    [InlineData("", false)]
    public void Only_an_http_address_is_a_music_id_address(string address, bool good) =>
        Assert.Equal(good, new Settings { MusicIdAddress = address }.MusicIdUri is not null);
}

/// <summary>Each drive's switch.</summary>
public sealed class DriveSwitchTests
{
    [Fact]
    public void Real_drives_are_used_and_virtual_ones_not_until_switched()
    {
        var settings = new Settings();
        var real = new Drives.FakeDrive("F:", "Strongthium Test Drive", "0001");
        var image = new Drives.FakeDrive("H:", "Strongthium Virtual Drive") { IsVirtual = true };
        Assert.True(settings.Uses(real));
        Assert.False(settings.Uses(image));
        settings.IncludeVirtualDrives = true;
        Assert.True(settings.Uses(image));

        settings.Use(real, false);
        settings.Use(image, false);
        Assert.False(settings.Uses(real));
        Assert.False(settings.Uses(image));
        // Another drive of the same model is its own.
        Assert.True(settings.Uses(new Drives.FakeDrive("G:", "Strongthium Test Drive", "0002")));

        settings.Drives["Strongthium Test Drive|0001"].ReadOffset = 6;
        settings.Use(real, true);
        Assert.True(settings.Uses(real));
        Assert.Equal(6, settings.Drives["Strongthium Test Drive|0001"].ReadOffset);
    }
}
