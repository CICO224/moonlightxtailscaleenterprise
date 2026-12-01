using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MoonlightTailscaleEnterprise;

/// <summary>Personal mode: set the wake relay (host, port, user, optional pinned host key).</summary>
public sealed class RelayDialog : Window
{
    private readonly TextBox _host = new();
    private readonly TextBox _port = new();
    private readonly TextBox _user = new();
    private readonly TextBox _hostKey = new() { FontFamily = new FontFamily("Cascadia Mono, Consolas"), TextWrapping = TextWrapping.Wrap, MinHeight = 54, AcceptsReturn = false };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };

    public RelayConfig? Result { get; private set; }

    public RelayDialog(RelayConfig current)
    {
        Title = "Wake relay";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _host.Text = current.Host;
        _port.Text = current.Port.ToString();
        _user.Text = current.User;
        _hostKey.Text = current.HostKey;
        _error.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");

        var body = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        body.Children.Add(new TextBlock { Text = "Wake relay", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        body.Children.Add(Caption("The always-on device on the PC's network that sends Wake-on-LAN. It must run the mxt-wake script (see relay/README.md)."));
        Field(body, "Relay address", _host, "Its Tailscale IP or MagicDNS name.");
        Field(body, "SSH port", _port, "22 for a Linux relay, 8022 for Termux on Android.");
        Field(body, "SSH user", _user, "The account the relay's wake keys belong to (e.g. mxt).");
        Field(body, "Host key (optional, recommended)", _hostKey,
            "Paste the relay's public host key (e.g. from 'cat /etc/ssh/ssh_host_ed25519_key.pub'). " +
            "When set, the app refuses to talk to anything else pretending to be the relay.");
        body.Children.Add(_error);

        var save = new Button { Content = "Save", MinWidth = 110, IsDefault = true };
        save.SetResourceReference(StyleProperty, "AccentButtonStyle");
        save.Click += (_, _) => Save();
        var cancel = new Button { Content = "Cancel", MinWidth = 110, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        var footer = new Border { Padding = new Thickness(24, 14, 24, 14), Child = buttons };
        footer.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorSecondaryBrush");
        DockPanel.SetDock(footer, Dock.Bottom);

        var root = new DockPanel();
        root.Children.Add(footer);
        root.Children.Add(body);
        Content = root;
        Loaded += (_, _) => _host.Focus();
    }

    private static TextBlock Caption(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 14) };
        t.SetResourceReference(StyleProperty, "Caption");
        return t;
    }

    private static void Field(Panel p, string label, Control box, string hint)
    {
        p.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) });
        p.Children.Add(box);
        p.Children.Add(Caption(hint));
    }

    private void Save()
    {
        var r = new RelayConfig
        {
            Host = _host.Text.Trim(),
            Port = int.TryParse(_port.Text.Trim(), out var port) ? port : 0,
            User = _user.Text.Trim(),
            HostKey = _hostKey.Text.Trim(),
        };
        var errors = Validation.ValidateRelay(r);
        if (errors.Count > 0)
        {
            _error.Text = string.Join("\n", errors.Select(e => "• " + char.ToUpper(e[0]) + e[1..]));
            _error.Visibility = Visibility.Visible;
            return;
        }
        Result = r;
        DialogResult = true;
    }
}
