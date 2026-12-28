using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Mangosteen.Tools;

namespace Mangosteen;

/// <summary>
/// What the current version brought, shown once after an update (a new installation gets the welcome window instead)
/// and from Settings. A release that brings something new replaces the list.
/// </summary>
internal sealed class WhatsNewWindow : ToolWindow
{
    private static readonly (string Glyph, string Title, string Text)[] Items =
    [
        ("\uEB42", "Watermark", "Text, a logo or both on photos and videos: one mark or tiles across the whole frame. On video the mark can bounce, fall like rain, or go in a circle or a spiral."),
        ("\uE774", "Website icons", "Favicon, on the back of the Convert wheel, turns a picture into an archive for a website: favicon.ico, PNGs, icons for iPhone and Android, and tags for the page."),
        ("\uE90F", "Important fixes", "Hide on video covers the whole area and leaves out the place of shooting. Other apps see the tags of MP4 and M4A after editing, and iPhone clips keep their place and date."),
    ];

    public WhatsNewWindow() : base(string.Format(L("What's New in Mangosteen {0}"), Program.Version), [], L("Continue"))
    {
        HideCancel();
        StatusText = "";
        var stack = new StackPanel { Width = 520 };
        stack.Children.Add(new TextBlock
        {
            Text = string.Format(L("What's New in Mangosteen {0}"), Program.Version), FontSize = 20, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 14),
        });
        foreach (var (glyph, title, text) in Items)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var icon = new TextBlock
            {
                Text = glyph, FontFamily = new FontFamily(Wheel.WheelGlyphs.FontFamily), FontSize = 20, Width = 36,
                Foreground = Brand.AccentBrush, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0),
            };
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = L(title), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            words.Children.Add(new TextBlock { Text = L(text), TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 2, 0, 0) });
            row.Children.Add(words);
            stack.Children.Add(row);
        }
        Body = stack;
        ActionEnabled = true;
    }

    protected override void Run() => Close();
}
