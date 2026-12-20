using System.Windows.Controls;

namespace Strongthium.CdKeeper.App;

public sealed partial class EmptyPage : UserControl
{
    public EmptyPage(string title, string glyph, string heading, string detail)
    {
        InitializeComponent();
        TitleText.Text = title;
        GlyphText.Text = glyph;
        HeadingText.Text = heading;
        DetailText.Text = detail;
    }
}
