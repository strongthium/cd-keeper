using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Strongthium.CdKeeper.App;

/// <summary>The settings. A value that isn't one (a number that isn't, a blank name) goes back to what it was.</summary>
public sealed partial class SettingsPage : UserControl
{
    private static readonly System.Net.Http.HttpClient Http = Updater.NewClient("cd-keeper");
    private const string Problem = "\uE783";
    private bool filling;

    public SettingsPage()
    {
        InitializeComponent();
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
        DiscPatternBox.Text = S.DiscFilePattern;
        StartBox.IsChecked = S.StartOnInsert;
        EjectBox.IsChecked = S.EjectWhenDone;
        VirtualBox.IsChecked = S.IncludeVirtualDrives;
        LimitBox.Text = S.DiscTimeLimitMinutes.ToString(CultureInfo.CurrentCulture);
        CtdbBox.IsChecked = S.CheckCtdb;
        AccurateRipBox.IsChecked = S.CheckAccurateRip;
        CoverBox.Text = S.CoverSize.ToString(CultureInfo.CurrentCulture);
        CountriesBox.Text = string.Join(", ", S.PreferredCountries);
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
        S.DiscFilePattern = Kept(DiscPatternBox.Text, S.DiscFilePattern);
        if (int.TryParse(LimitBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var minutes) && minutes is >= 1 and <= 240) S.DiscTimeLimitMinutes = minutes;
        if (int.TryParse(CoverBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var size) && size is >= 200 and <= 4000) S.CoverSize = size;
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
        Save();
    }
}
