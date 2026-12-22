using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Strongthium.CdKeeper.Drives;

namespace Strongthium.CdKeeper.App;

/// <summary>A drive on the Settings page: whether it's used, and its read offset.</summary>
public sealed class DriveSetting(ICdDrive drive) : INotifyPropertyChanged
{
    public ICdDrive Drive { get; } = drive;
    public string Letter => Drive.Letter;
    public string Name => Drive.IsVirtual ? $"{Drive.Name} (virtual)" : Drive.Name;

    /// <summary>Its serial number, and where its read offset comes from.</summary>
    public string Note
    {
        get
        {
            var offset = App.Store.Offset(Drive);
            var from = offset.Source switch
            {
                OffsetSource.Listed => "Read offset from the list of drives.",
                OffsetSource.Learned => $"Read offset learned from {DriveOffsets.DiscsNeeded} discs.",
                OffsetSource.Typed => "Read offset typed in.",
                OffsetSource.Purged => $"This model's drives don't all have the same read offset. {Learning(offset)}",
                _ => $"Its read offset isn't known yet. {Learning(offset)}",
            };
            return Drive.Serial is { Length: > 0 } serial ? $"Serial number {serial}. {from}" : from;
        }
    }

    /// <summary>How learning a drive's read offset is going, here and on the Discs page.</summary>
    public static string Learning(DriveOffset offset)
    {
        var guess = offset.Guess.ToString("+0;-0;0", CultureInfo.CurrentCulture);
        var soFar = offset.Discs switch { 0 => "", 1 => $": 1 so far, which says {guess}", _ => $": {offset.Discs} so far agree on {guess}" };
        return $"It's learned from {DriveOffsets.DiscsNeeded} CDs that CTDB has{soFar}.";
    }

    public bool Use
    {
        get => App.Settings.Uses(Drive);
        set
        {
            if (value == Use) return;
            App.Store.Update(s => s.Use(Drive, value));
            App.Keeper?.Watch(Drive);
        }
    }

    /// <summary>The read offset, once it's known. Typed: a number of samples from -3000 to 3000, or blank for the list's, or
    /// to have it learned again.</summary>
    public string Offset
    {
        get => App.Store.Offset(Drive).Samples?.ToString(CultureInfo.CurrentCulture) ?? "";
        set
        {
            var text = value.Trim();
            if (text.Length == 0) App.Store.SetReadOffset(Drive, null);
            else if (int.TryParse(text.TrimStart('+'), NumberStyles.AllowLeadingSign, CultureInfo.CurrentCulture, out var offset) && offset is >= -3000 and <= 3000)
                App.Store.SetReadOffset(Drive, offset);
            Changed();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The settings changed, here or elsewhere: shown again.</summary>
    public void Changed()
    {
        foreach (var name in new[] { nameof(Use), nameof(Offset), nameof(Note) }) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>The settings. A value that isn't one (a number that isn't, a blank name) goes back to what it was.</summary>
public sealed partial class SettingsPage : UserControl
{
    private readonly List<DriveSetting> drives;
    private static readonly System.Net.Http.HttpClient Http = Updater.NewClient("cd-keeper");
    private const string Problem = "\uE783";
    private bool filling;

    public SettingsPage()
    {
        InitializeComponent();
        drives = [.. App.Drives.Select(d => new DriveSetting(d))];
        DriveList.ItemsSource = drives;
        NoDrives.Visibility = drives.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // A drive switched on or off on the Discs page, or an offset learned by the line, shows here too.
        App.Store.Changed += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            foreach (var drive in drives) drive.Changed();
        });
        Fill();
        if (App.SettingsProblem is { } problem)
        {
            ProblemText.Text = problem;
            ProblemCard.Visibility = Visibility.Visible;
        }
        if (Program.Sample) ShowTest("Not asked", "This is the sample, so the server isn't asked.");
    }

    private static Settings S => App.Settings;

    private void Fill()
    {
        filling = true;
        AddressBox.Text = S.MusicIdAddress;
        KeyBox.Password = Program.Sample ? "" : S.MusicIdKey ?? "";
        FolderBox.Text = S.MusicFolder;
        FolderPatternBox.Text = S.FolderPattern;
        FilePatternBox.Text = S.FilePattern;
        DiscFolderBox.Text = S.DiscFolderPattern;
        DiscPatternBox.Text = S.DiscFilePattern;
        // Only without folders of their own do a set's files need the disc in their names.
        DiscPatternLabel.Visibility = DiscPatternBox.Visibility = S.DiscFolderPattern.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        StartBox.IsChecked = S.StartOnInsert;
        EjectBox.IsChecked = S.EjectWhenDone;
        VirtualBox.IsChecked = S.IncludeVirtualDrives;
        LimitBox.Text = S.DiscTimeLimitMinutes.ToString(CultureInfo.CurrentCulture);
        CtdbBox.IsChecked = S.CheckCtdb;
        AccurateRipBox.IsChecked = S.CheckAccurateRip;
        LengthBox.Text = S.ListLength.ToString(CultureInfo.CurrentCulture);
        CoverBox.Text = S.CoverSize.ToString(CultureInfo.CurrentCulture);
        CountriesBox.Text = string.Join(", ", S.PreferredCountries);
        TrayBox.IsChecked = S.CloseToTray;
        NotifyBox.IsChecked = S.Notify;
        SoundBox.IsChecked = S.Sound;
        ArtBox.IsChecked = S.AllArt;
        AskBox.SelectedIndex = (int)S.AskAlbum;
        filling = false;
    }

    private void Save()
    {
        if (filling) return;
        App.SaveSettings();
    }

    private void Address_LostFocus(object sender, RoutedEventArgs e)
    {
        var text = AddressBox.Text.Trim();
        if (text.Length == 0) text = Settings.DefaultMusicId;
        if (text == S.MusicIdAddress) return;
        S.MusicIdAddress = text;
        Save();
        if (S.MusicIdUri is null) ShowTest("That isn't an address", "It's http:// or https://, then the server's name or IP address and its port, such as http://127.0.0.1:7845.", Problem);
    }

    private void Key_LostFocus(object sender, RoutedEventArgs e)
    {
        if (Program.Sample || KeyBox.Password == (S.MusicIdKey ?? "")) return;
        S.MusicIdKey = KeyBox.Password;
        Save();
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (Program.Sample) return;
        Address_LostFocus(sender, e);
        Key_LostFocus(sender, e);
        if (S.MusicIdUri is not { } address) return;
        TestButton.IsEnabled = false;
        ShowTest("Asking…", address.ToString(), "");
        try
        {
            var status = await new MusicIdClient(Http, address, S.MusicIdKey).StatusAsync();
            if (!status.Ready && status.Export is null)
                ShowTest($"music-id {status.Version} is there, but has no data yet", status.Building ?? "It's still building it.", Problem);
            else if (!status.HasDiscLookups)
                ShowTest($"music-id {status.Version} answers, but can't look up discs",
                    "It's older than music-id's disc lookups: update it, and CD Keeper finds discs by their own titles (CD-Text) until then.", Problem);
            else
                ShowTest($"music-id {status.Version} answers, and knows {status.DiscIds:N0} disc IDs",
                    $"MusicBrainz export {status.Export}" + (status.Ready ? "." : ", still building its AcoustID data."), "\uE73E");
        }
        catch (MusicIdException exception)
        {
            ShowTest("music-id didn't answer", exception.Message, Problem);
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }

    private void ShowTest(string title, string detail, string icon = "\uE946")
    {
        TestIcon.Text = icon;
        TestIcon.Foreground = icon == Problem ? (Brush)FindResource("TextFillColorSecondaryBrush") : (Brush)FindResource("AccentTextFillColorPrimaryBrush");
        TestTitle.Text = title;
        TestDetail.Text = detail;
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Where the albums go", InitialDirectory = Directory.Exists(S.MusicFolder) ? S.MusicFolder : Settings.DefaultMusicFolder };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        FolderBox.Text = dialog.FolderName;
        Text_LostFocus(FolderBox, e);
    }

    private void Text_LostFocus(object sender, RoutedEventArgs e)
    {
        if (filling) return;
        static string Kept(string text, string otherwise) => text.Trim() is { Length: > 0 } t ? t : otherwise;
        S.MusicFolder = Kept(FolderBox.Text, S.MusicFolder);
        S.FolderPattern = Kept(FolderPatternBox.Text, S.FolderPattern);
        S.FilePattern = Kept(FilePatternBox.Text, S.FilePattern);
        var discs = DiscFolderBox.Text.Trim();
        S.DiscFolderPattern = discs.Length == 0 || discs.Contains("{disc}", StringComparison.OrdinalIgnoreCase) ? discs : discs + " {disc}";
        S.DiscFilePattern = Kept(DiscPatternBox.Text, S.DiscFilePattern);
        if (int.TryParse(LimitBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var minutes) && minutes is >= 1 and <= 240) S.DiscTimeLimitMinutes = minutes;
        if (int.TryParse(CoverBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var size) && size is >= 200 and <= 4000) S.CoverSize = size;
        if (int.TryParse(LengthBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var most) && most is >= 0 and <= 100_000) S.ListLength = most;
        S.PreferredCountries = [.. CountriesBox.Text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(code => code.ToUpperInvariant()).Where(code => code.Length == 2 && code.All(char.IsAsciiLetter)).Distinct()];
        Save();
        Fill();
    }

    private void Check_Click(object sender, RoutedEventArgs e)
    {
        S.StartOnInsert = StartBox.IsChecked == true;
        S.EjectWhenDone = EjectBox.IsChecked == true;
        S.IncludeVirtualDrives = VirtualBox.IsChecked == true;
        S.CheckCtdb = CtdbBox.IsChecked == true;
        S.CloseToTray = TrayBox.IsChecked == true;
        S.Notify = NotifyBox.IsChecked == true;
        S.Sound = SoundBox.IsChecked == true;
        S.AllArt = ArtBox.IsChecked == true;
        Save();
    }

    private void Ask_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (filling || AskBox.SelectedIndex < 0) return;
        S.AskAlbum = (AskAlbum)AskBox.SelectedIndex;
        Save();
    }
}
