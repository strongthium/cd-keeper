using System.Windows;
using System.Windows.Controls;

namespace Strongthium.CdKeeper.App;

public sealed partial class MainWindow : Window
{
    private readonly Dictionary<string, Func<UserControl>> pages;
    private readonly Dictionary<string, UserControl> made = [];
    private Window? about;

    public MainWindow()
    {
        InitializeComponent();
        Logo.Source = App.Icon;
        Icon = App.Icon;
        pages = new()
        {
            ["discs"] = () => new DiscsPage(),
            ["queue"] = () => new EmptyPage("Queue", "\uE823", "Nothing waiting",
                "Discs that have been read go here while they're encoded and tagged, after the drive has ejected them."),
            ["kept"] = () => new EmptyPage("Kept", "\uE93C", "No albums kept yet",
                "The albums backed up since CD Keeper started go here, with how each was checked."),
            ["tags"] = () => new EmptyPage("Needs tags", "\uE8EC", "Nothing needs a hand",
                "Discs music-id didn't know are kept anyway and wait here, to be tagged when music-id knows them or you pick the album."),
            ["settings"] = () => new SettingsPage(),
        };
        var start = Program.StartPage is { } asked && pages.ContainsKey(asked) ? asked : "discs";
        var tab = start switch
        {
            "queue" => QueueTab,
            "kept" => KeptTab,
            "tags" => TagsTab,
            "settings" => SettingsTab,
            _ => DiscsTab,
        };
        tab.IsChecked = true;
        Loaded += (_, _) =>
        {
            if (Program.ShowAbout) About_Click(this, new RoutedEventArgs());
        };
    }

    private void Page_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string name } || !pages.TryGetValue(name, out var make)) return;
        if (!made.TryGetValue(name, out var page)) made[name] = page = make();
        Page.Content = page;
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        if (about is null)
        {
            about = new Window { Title = "About CD Keeper", Icon = App.Icon, Owner = this, Width = 900, Height = 780, MinWidth = 560, MinHeight = 400, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new AboutPage() };
            about.Closed += (_, _) => about = null;
        }
        about.Show();
        about.Activate();
    }
}
