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
        AutoPlay.Quiet(this);
        Logo.Source = App.Icon;
        Icon = App.Icon;
        pages = new()
        {
            ["discs"] = () => new DiscsPage(),
            ["queue"] = () => new ListPage(ListKind.Queue),
            ["kept"] = () => new ListPage(ListKind.Kept),
            ["tags"] = () => new ListPage(ListKind.NeedsTags),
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
