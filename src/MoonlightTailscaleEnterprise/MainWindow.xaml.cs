using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MoonlightTailscaleEnterprise;

/// <summary>View over <see cref="AppController"/>. Created when opened and destroyed when closed.</summary>
public partial class MainWindow : Window
{
    private readonly AppController _c;

    public MainWindow(AppController controller)
    {
        _c = controller;
        InitializeComponent();
        HostList.ItemsSource = _c.Hosts;
        StatusText.Text = _c.LastMessage;

        _c.StatusChanged += OnStatusChanged;
        _c.Message += OnMessage;
        _c.Hosts.CollectionChanged += Hosts_CollectionChanged;

        SyncSettings();
        OnStatusChanged();
        Loaded += (_, _) => _ = _c.RefreshAsync();
    }

    private EffectiveConfig Cfg => _c.Config;

    private void OnMessage(string text) => StatusText.Text = text;

    private void Hosts_CollectionChanged(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        UpdateEmptyState();

    private void OnStatusChanged()
    {
        UpdateEmptyState();
        UpdateConnectionCards();
        SyncSettings();
    }

    public void SyncSettings()
    {
        var managed = Cfg.IsManaged;
        var company = string.IsNullOrWhiteSpace(Cfg.Company?.CompanyName) ? "your admin" : Cfg.Company!.CompanyName;
        SubtitleText.Text = managed
            ? $"Managed by {company} · wake your PC and start streaming with one click"
            : "Wake your PC and start streaming with one click";

        StartupToggle.IsChecked = AutoStart.IsEnabled;
        TrayToggle.IsChecked = Cfg.User.CloseToTray;
        MoonlightPathText.Text = Cfg.MoonlightPath + (managed && Cfg.Company?.MoonlightPath is { Length: > 0 } ? "  (set by admin)" : "");
        BrowseButton.IsEnabled = !(managed && Cfg.Company?.MoonlightPath is { Length: > 0 });

        // Relay
        var relay = Cfg.Relay;
        RelayCaption.Text = !relay.IsConfigured
            ? "Not set up yet: add the relay that wakes your PCs"
            : $"{relay.User}@{relay.Host}:{relay.Port}" +
              (string.IsNullOrWhiteSpace(relay.HostKey) ? " · host key trusted on first use" : " · host key pinned") +
              (managed ? $" · set by {company}" : "");
        EditRelayButton.Visibility = managed ? Visibility.Collapsed : Visibility.Visible;
        EditRelayButton.Content = relay.IsConfigured ? "Edit…" : "Set up…";
        TestRelayButton.IsEnabled = relay.IsConfigured && WakeClient.HasKey;

        // Key
        var hasKey = WakeClient.HasKey;
        KeyCaption.Text = hasKey
            ? "Ready · this device's own key, used only to ask the relay to wake your PCs"
            : "Not created yet: create one, then send the access request to whoever runs the relay";
        CreateKeyButton.Visibility = hasKey ? Visibility.Collapsed : Visibility.Visible;
        AccessButton.Visibility = hasKey ? Visibility.Visible : Visibility.Collapsed;

        ConfigPathText.Text = managed
            ? $"Company: {Cfg.CompanySource}\nYours: {ConfigStore.UserFile}"
            : ConfigStore.UserFile;
    }

    private void UpdateEmptyState() =>
        EmptyState.Visibility = _c.Hosts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    // ------------------------------------------------------------------ connection cards

    private void UpdateConnectionCards()
    {
        var ts = _c.Tailscale;
        if (ts == null) return;
        if (!ts.Installed)
        {
            SetDot(TsDot, "SystemFillColorCriticalBrush");
            TsText.Text = "Not installed";
            TsConnect.Content = "Download";
            TsConnect.Visibility = Visibility.Visible;
        }
        else if (ts.Connected)
        {
            SetDot(TsDot, "SystemFillColorSuccessBrush");
            TsText.Text = $"Connected as {ts.SelfName} · {ts.SelfIp}" + (string.IsNullOrEmpty(ts.Tailnet) ? "" : $" · {ts.Tailnet}");
            TsConnect.Visibility = Visibility.Collapsed;
        }
        else
        {
            SetDot(TsDot, "SystemFillColorCriticalBrush");
            TsText.Text = ts.BackendState switch
            {
                "Stopped" => "Disconnected",
                "NeedsLogin" => "Signed out",
                "NotRunning" => "Service not running",
                var s => s,
            };
            TsConnect.Content = "Open Tailscale";
            TsConnect.Visibility = Visibility.Visible;
        }

        var relay = Cfg.Relay;
        if (!relay.IsConfigured)
        {
            SetDot(RelayDot, "SystemFillColorCautionBrush");
            RelayText.Text = "Not set up";
            return;
        }
        var peer = ts.FindPeer(relay.Host);
        if (peer == null) { SetDot(RelayDot, "SystemFillColorCautionBrush"); RelayText.Text = $"{relay.Host} · not seen in tailnet"; }
        else if (peer.Online) { SetDot(RelayDot, "SystemFillColorSuccessBrush"); RelayText.Text = $"{peer.HostName} · Online"; }
        else { SetDot(RelayDot, "SystemFillColorCriticalBrush"); RelayText.Text = $"{peer.HostName} · Offline"; }
    }

    private static void SetDot(System.Windows.Shapes.Ellipse dot, string brushKey) =>
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, brushKey);

    // ------------------------------------------------------------------ dialogs

    private async Task TestNetworkAsync(HostViewModel h)
    {
        _c.Log($"Testing the connection to {h.Name}…");
        var ports = new[] { 47984, 47989, 48010 };
        var pingTask = Tailscale.PingAsync(h.Address);
        var portTasks = ports.Select(p => Net.TcpOpenAsync(h.Address, p, 2000)).ToArray();
        var ping = await pingTask;
        var open = await Task.WhenAll(portTasks);
        var sb = new StringBuilder();
        sb.AppendLine($"tailscale ping {h.Address}");
        sb.AppendLine(ping.Output);
        sb.AppendLine();
        for (int i = 0; i < ports.Length; i++)
            sb.AppendLine($"Sunshine TCP {ports[i]}: {(open[i] ? "open" : "no response")}");
        _c.Log($"Network test for {h.Name} finished");
        if (IsLoaded) InfoDialog.Show(this, $"Network test · {h.Name}", sb.ToString());
    }

    private void ShowDetails(HostViewModel h)
    {
        var peer = h.Peer;
        var relay = Cfg.Relay;
        var relayPeer = _c.Tailscale?.FindPeer(relay.Host);
        var sb = new StringBuilder();
        sb.AppendLine($"Name            {h.Name}");
        sb.AppendLine($"Address         {h.Address}");
        sb.AppendLine($"Status          {h.StatusText}");
        sb.AppendLine($"Apps            {string.Join(", ", h.Config.Apps)}");
        sb.AppendLine($"Default app     {h.Config.DefaultApp}");
        sb.AppendLine($"Wake ID         {h.Config.EffectiveWakeId}");
        sb.AppendLine();
        if (peer != null)
        {
            sb.AppendLine($"Tailscale name  {peer.HostName} ({peer.DnsName.TrimEnd('.')})");
            sb.AppendLine($"Tailscale       {(peer.Online ? "online" : "offline")}");
            sb.AppendLine($"OS              {peer.Os}");
            if (DateTime.TryParse(peer.LastSeen, out var seen) && seen.Year > 2000)
                sb.AppendLine($"Last seen       {seen.ToLocalTime():g}");
            sb.AppendLine($"Connection      {(!string.IsNullOrEmpty(peer.CurAddr) ? $"direct ({peer.CurAddr})" : !string.IsNullOrEmpty(peer.Relay) ? $"relay ({peer.Relay})" : "-")}");
        }
        else sb.AppendLine("Tailscale       not found in your tailnet");
        sb.AppendLine();
        sb.AppendLine($"Wake relay      {(relay.IsConfigured ? $"{relay.User}@{relay.Host}:{relay.Port}" : "not set up")}");
        if (relayPeer != null) sb.AppendLine($"Relay status    {relayPeer.HostName} · {(relayPeer.Online ? "online" : "offline")}");
        InfoDialog.Show(this, $"Details · {h.Name}", sb.ToString());
    }

    private void EditHost(HostViewModel? h)
    {
        if (Cfg.IsManaged)
        {
            if (h != null) return;
            var pick = new HostDialog(Cfg.Company!.Pcs, Cfg.User.MyCompanyPcs, Cfg.Company.CompanyName) { Owner = this };
            if (pick.ShowDialog() == true && pick.Result != null) _c.AddCompanyPc(pick.Result.Name);
            return;
        }
        var dlg = new HostDialog(h?.Config.Clone()) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        if (h == null) _c.AddHost(dlg.Result);
        else _c.ReplaceHost(h, dlg.Result);
    }

    private void RemoveHost(HostViewModel h)
    {
        var extra = Cfg.IsManaged ? "\n\nYou can add it back from the company list any time." : "\n\nIt stays paired in Moonlight.";
        var r = MessageBox.Show(this, $"Remove {h.Name} from your list?{extra}", "Remove PC",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r == MessageBoxResult.Yes) _c.RemoveHost(h);
    }

    private void ShowAccessRequest()
    {
        var key = WakeClient.PublicKey;
        if (key == null) return;
        var ids = _c.Hosts.Select(h => h.Config.EffectiveWakeId).Where(Validation.IsWakeId).Distinct().ToList();
        if (ids.Count == 0)
        {
            MessageBox.Show(this, "Add your PC first, so the request says which PC this device may wake.",
                Installer.DisplayName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var line = WakeClient.AccessLine(ids, key);
        var text = $"# {Environment.UserName} on {Environment.MachineName} — may wake: {string.Join(", ", ids)}\n{line}";
        InfoDialog.Show(this, "Request wake access",
            text,
            copyText: text,
            intro: "Send this to whoever manages the wake relay. They add it to the relay's authorized_keys file. " +
                   "It only lets this device wake the PCs listed. It isn't a password, so it's safe to send by chat or email.");
    }

    // ------------------------------------------------------------------ menus

    private ContextMenu BuildHostMenu(HostViewModel h)
    {
        var m = new ContextMenu();
        var iconFont = (System.Windows.Media.FontFamily)FindResource("IconFont");
        void Item(string header, string glyph, Action click, bool enabled = true)
        {
            var mi = new MenuItem
            {
                Header = header, IsEnabled = enabled,
                Icon = new TextBlock { Text = glyph, FontFamily = iconFont, FontSize = 14 },
            };
            mi.Click += (_, _) => click();
            m.Items.Add(mi);
        }

        var waking = h.Pending != null;
        foreach (var app in h.Config.Apps)
        {
            var a = app;
            if (h.State == HostState.Online) Item($"Stream {a}", "", () => _c.StartStream(h, a));
            else Item($"Wake & stream {a}", "", () => _ = _c.WakeAsync(h, true, a), !waking);
        }
        Item("Wake PC", "", () => _ = _c.WakeAsync(h, false, h.Config.DefaultApp), !waking);
        if (waking) Item("Stop waiting", "", () => _c.CancelWake(h));
        m.Items.Add(new Separator());
        Item("Test network", "", () => _ = TestNetworkAsync(h));
        Item("View details", "", () => ShowDetails(h));
        m.Items.Add(new Separator());
        if (!Cfg.IsManaged) Item("Edit PC…", "", () => EditHost(h));
        Item("Remove from my list", "", () => RemoveHost(h));
        return m;
    }

    private void HostCard_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: HostViewModel h } fe) return;
        var m = BuildHostMenu(h);
        m.PlacementTarget = fe;
        m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        m.IsOpen = true;
        e.Handled = true;
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: HostViewModel h } b) return;
        var m = BuildHostMenu(h);
        m.PlacementTarget = b;
        m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        m.IsOpen = true;
    }

    private void Primary_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: HostViewModel h }) _c.PrimaryAction(h);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _c.Log("Refreshing…");
        await _c.RefreshAsync();
        _c.Log("Up to date");
    }

    private void TsConnect_Click(object sender, RoutedEventArgs e)
    {
        if (_c.Tailscale is { Installed: false })
            Process.Start(new ProcessStartInfo("https://tailscale.com/download/windows") { UseShellExecute = true });
        else Tailscale.OpenGui();
    }

    private void AddPc_Click(object sender, RoutedEventArgs e) => EditHost(null);

    // ------------------------------------------------------------------ settings

    private void EditRelay_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new RelayDialog(Cfg.Relay.Clone()) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.Result != null) _c.SetRelay(dlg.Result);
    }

    private async void TestRelay_Click(object sender, RoutedEventArgs e)
    {
        TestRelayButton.IsEnabled = false;
        try
        {
            var r = await _c.TestRelayAsync();
            if (!IsLoaded) return;
            MessageBox.Show(this, r.Ok ? "The relay accepted this device's wake key." : r.Message,
                "Wake relay test", MessageBoxButton.OK, r.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally { if (IsLoaded) SyncSettings(); }
    }

    private async void CreateKey_Click(object sender, RoutedEventArgs e)
    {
        CreateKeyButton.IsEnabled = false;
        try
        {
            if (await _c.CreateKeyAsync() && IsLoaded) ShowAccessRequest();
        }
        finally { CreateKeyButton.IsEnabled = true; }
    }

    private void RequestAccess_Click(object sender, RoutedEventArgs e) => ShowAccessRequest();

    private void StartupToggle_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AutoStart.Set(StartupToggle.IsChecked == true);
            _c.Log(StartupToggle.IsChecked == true ? "Will start with Windows (in the tray)" : "Won't start with Windows");
        }
        catch (Exception ex) { _c.Log($"Couldn't change startup: {ex.Message}"); }
        SyncSettings();
    }

    private void TrayToggle_Click(object sender, RoutedEventArgs e) => _c.SetCloseToTray(TrayToggle.IsChecked == true);

    private void OpenMoonlight_Click(object sender, RoutedEventArgs e)
    {
        try { Moonlight.Open(Cfg.MoonlightPath); } catch (Exception ex) { _c.Log($"Couldn't open Moonlight: {ex.Message}"); }
    }

    private void BrowseMoonlight_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Locate Moonlight.exe",
            Filter = "Moonlight|Moonlight.exe",
            FileName = Path.GetFileName(Cfg.MoonlightPath),
        };
        try { dlg.InitialDirectory = Path.GetDirectoryName(Cfg.MoonlightPath); } catch { }
        if (dlg.ShowDialog(this) == true)
        {
            _c.SetMoonlightPath(dlg.FileName);
            SyncSettings();
        }
    }

    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        _c.Reload();
        _c.Log(Cfg.IsManaged ? "Settings reloaded (company config found)" : "Settings reloaded");
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{ConfigStore.UserFile}\"") { UseShellExecute = true });

    // ------------------------------------------------------------------ lifetime

    protected override void OnClosed(EventArgs e)
    {
        _c.StatusChanged -= OnStatusChanged;
        _c.Message -= OnMessage;
        _c.Hosts.CollectionChanged -= Hosts_CollectionChanged;
        HostList.ItemsSource = null;
        base.OnClosed(e);
    }
}
