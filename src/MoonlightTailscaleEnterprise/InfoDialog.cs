using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MoonlightTailscaleEnterprise;

/// <summary>Simple themed dialog that shows selectable monospace text, with an optional Copy button.</summary>
public static class InfoDialog
{
    public static void Show(Window owner, string title, string text, string? copyText = null, string? intro = null)
    {
        var box = new TextBox
        {
            Text = text.TrimEnd(),
            IsReadOnly = true,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
        };
        var close = new Button { Content = "Close", MinWidth = 96, IsDefault = copyText == null, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        if (copyText == null) close.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (copyText != null)
        {
            var copy = new Button { Content = "Copy", MinWidth = 96, IsDefault = true };
            copy.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
            copy.Click += (_, _) =>
            {
                try { Clipboard.SetText(copyText); copy.Content = "Copied"; } catch { copy.Content = "Copy failed"; }
            };
            buttons.Children.Add(copy);
        }
        buttons.Children.Add(close);

        var footer = new Border { Padding = new Thickness(24, 14, 24, 14), Child = buttons };
        footer.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorSecondaryBrush");
        DockPanel.SetDock(footer, Dock.Bottom);

        var heading = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(heading, Dock.Top);
        var body = new DockPanel { Margin = new Thickness(24, 20, 24, 16) };
        body.Children.Add(heading);
        if (intro != null)
        {
            var t = new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(t, Dock.Top);
            body.Children.Add(t);
        }
        body.Children.Add(box);

        var root = new DockPanel();
        root.Children.Add(footer);
        root.Children.Add(body);

        var w = new Window
        {
            Title = title,
            Owner = owner,
            Content = root,
            Width = 640, Height = 460, MinWidth = 400, MinHeight = 260,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.CanResize,
        };
        close.Click += (_, _) => w.Close();
        w.ShowDialog();
    }
}
