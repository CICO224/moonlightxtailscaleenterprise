using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace MoonlightTailscaleEnterprise;

/// <summary>
/// Everything that keeps running while the app sits in the tray: config, status polling,
/// waking and streaming. The main window is only a view over this and is destroyed when hidden.
/// </summary>
public sealed class AppController
{
    private const int TrayRefreshSeconds = 30;
    private const int WakingRefreshSeconds = 3;

    private readonly DispatcherTimer _timer;
    private bool _refreshing;
    private DateTime _lastRefresh = DateTime.MinValue;

    public EffectiveConfig Config { get; private set; }
    public TailscaleStatus? Tailscale { get; private set; }
    public ObservableCollection<HostViewModel> Hosts { get; } = new();
    public string LastMessage { get; private set; } = "Ready";

    /// <summary>True while the main window is open: poll at the normal rate.</summary>
    public bool WindowOpen { get; set; }

    public event Action? StatusChanged;
    public event Action<string>? Message;

    public AppController()
    {
        Config = ConfigStore.Load();
        RebuildHosts();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += async (_, _) =>
        {
            var waking = Hosts.Any(h => h.Pending != null);
            if (WindowOpen) foreach (var h in Hosts) h.Tick();
            var every = waking ? WakingRefreshSeconds : WindowOpen ? Config.User.RefreshSeconds : TrayRefreshSeconds;
            if ((DateTime.Now - _lastRefresh).TotalSeconds >= every) await RefreshAsync();
        };
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    public void Log(string message)
    {
        LastMessage = $"{DateTime.Now:HH:mm:ss}  {message}";
        Message?.Invoke(LastMessage);
    }

    private void RebuildHosts()
    {
        Hosts.Clear();
        foreach (var h in Config.Hosts) Hosts.Add(new HostViewModel(h));
    }

    /// <summary>Re-reads user and company settings (e.g. after an admin updates company.json).</summary>
    public void Reload()
    {
        Config = ConfigStore.Load();
        RebuildHosts();
        StatusChanged?.Invoke();
        _ = RefreshAsync();
    }

    private void SaveUser() => ConfigStore.SaveUser(Config.User);

    private static Window? Owner => App.Current.MainWindowIfOpen;

    // ------------------------------------------------------------------ status

    public async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        _lastRefresh = DateTime.Now;
        try
        {
            var tsTask = MoonlightTailscaleEnterprise.Tailscale.GetStatusAsync();
            var hosts = Hosts.ToList();
            var portTasks = hosts.Select(h => Net.TcpOpenAsync(h.Address, Moonlight.SunshinePort, 1500)).ToList();
            Tailscale = await tsTask;
            var ports = await Task.WhenAll(portTasks);
            for (int i = 0; i < hosts.Count; i++)
                if (Hosts.Contains(hosts[i])) hosts[i].Update(Tailscale, ports[i]);
            ProcessPending();
            UpdateTrayTooltip();
            StatusChanged?.Invoke();
        }
        finally { _refreshing = false; }
    }

    private void UpdateTrayTooltip()
    {
        if (Tailscale == null) return;
        var tip = Tailscale.Connected ? "Tailscale connected" : "Tailscale disconnected";
        var online = Hosts.Count(h => h.State == HostState.Online);
        App.Current.SetTrayTooltip($"{Installer.DisplayName}\n{tip} · {online}/{Hosts.Count} PCs online");
    }

    private void ProcessPending()
    {
        foreach (var h in Hosts.Where(h => h.Pending != null).ToList())
        {
            var p = h.Pending!;
            var elapsed = (int)(DateTime.Now - p.Started).TotalSeconds;
            if (h.SunshineUp)
            {
                h.Pending = null;
                h.Update(Tailscale, true);
                if (p.StreamWhenReady)
                {
                    Log($"{h.Name} is online after {elapsed}s — starting {p.App}");
                    App.Current.Notify(h.Name, $"Your PC is awake. Starting {p.App}…");
                    StartStream(h, p.App);
                }
                else
                {
                    Log($"{h.Name} is online after {elapsed}s");
                    App.Current.Notify(h.Name, "Your PC is awake and ready to stream.");
                }
            }
            else if (elapsed > Config.WakeTimeoutSeconds)
            {
                h.Pending = null;
                h.Update(Tailscale, false);
                Log($"{h.Name} didn't come online within {Config.WakeTimeoutSeconds}s");
                App.Current.Notify(h.Name, "The PC didn't wake up. Check Wake-on-LAN and the relay.");
            }
        }
    }

    // ------------------------------------------------------------------ actions

    public void PrimaryAction(HostViewModel h)
    {
        if (Tailscale != null && !Tailscale.Connected)
        {
            var r = Ask("Tailscale isn't connected, so your PC can't be reached.\n\nOpen Tailscale to connect?",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r == MessageBoxResult.Yes) MoonlightTailscaleEnterprise.Tailscale.OpenGui();
            return;
        }
        if (h.Pending != null) return;
        if (h.State == HostState.Online) StartStream(h, h.Config.DefaultApp);
        else _ = WakeAsync(h, true, h.Config.DefaultApp);
    }

    public void StartStream(HostViewModel h, string app)
    {
        var path = Config.MoonlightPath;
        if (!File.Exists(path))
        {
            Ask($"Moonlight wasn't found at:\n{path}\n\nInstall Moonlight or set its location under Settings › Moonlight.",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        try
        {
            Moonlight.Stream(path, h.Config, app);
            Log($"Streaming {app} from {h.Name}");
        }
        catch (Exception ex) { Log($"Couldn't start Moonlight: {ex.Message}"); }
    }

    public async Task WakeAsync(HostViewModel h, bool stream, string app)
    {
        h.Pending = new PendingWake { StreamWhenReady = stream, App = app };
        h.Update(Tailscale, h.SunshineUp);
        Log($"Waking {h.Name}…");
        StatusChanged?.Invoke();

        var r = await WakeClient.WakeAsync(Config.Relay, h.Config.EffectiveWakeId);
        if (r.Ok)
        {
            Log($"Wake signal sent to {h.Name}. Waiting for it to come online…");
            return;
        }
        h.Pending = null;
        h.Update(Tailscale, h.SunshineUp);
        Log($"Couldn't wake {h.Name}: {r.Message}");
        Ask($"Couldn't wake {h.Name}.\n\n{r.Message}" + (string.IsNullOrWhiteSpace(r.Detail) ? "" : $"\n\nDetails: {Trim(r.Detail)}"),
            MessageBoxButton.OK, MessageBoxImage.Warning);
        StatusChanged?.Invoke();
    }

    private static string Trim(string s) => s.Length > 400 ? s[..400] + "…" : s;

    public void CancelWake(HostViewModel h)
    {
        h.Pending = null;
        h.Update(Tailscale, h.SunshineUp);
        Log($"Stopped waiting for {h.Name}");
    }

    public async Task<WakeResult> TestRelayAsync()
    {
        Log("Testing the wake relay…");
        var r = await WakeClient.PingAsync(Config.Relay);
        Log(r.Ok ? "Wake relay accepted this device" : "Wake relay test failed: " + r.Message);
        return r;
    }

    public async Task<bool> CreateKeyAsync()
    {
        var r = await WakeClient.CreateKeyAsync();
        var ok = r.ExitCode == 0 && WakeClient.HasKey;
        Log(ok ? "Wake key created" : "Couldn't create the wake key: " + r.Output);
        StatusChanged?.Invoke();
        return ok;
    }

    // ------------------------------------------------------------------ PC list

    /// <summary>Personal mode: add a PC the user entered.</summary>
    public void AddHost(HostConfig cfg)
    {
        if (Config.IsManaged) return;
        Config.User.Hosts.Add(cfg);
        SaveUser();
        Hosts.Add(new HostViewModel(cfg));
        Log($"Added {cfg.Name}");
        _ = RefreshAsync();
    }

    /// <summary>Company mode: add a PC from the admin's catalog to this user's list.</summary>
    public void AddCompanyPc(string name)
    {
        if (!Config.IsManaged || Config.User.MyCompanyPcs.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        Config.User.MyCompanyPcs.Add(name);
        SaveUser();
        RebuildHosts();
        Log($"Added {name}");
        _ = RefreshAsync();
    }

    public void ReplaceHost(HostViewModel h, HostConfig cfg)
    {
        if (Config.IsManaged) return;
        var i = Config.User.Hosts.IndexOf(h.Config);
        if (i >= 0) Config.User.Hosts[i] = cfg;
        h.Replace(cfg);
        SaveUser();
        Log($"Saved {cfg.Name}");
        _ = RefreshAsync();
    }

    public void RemoveHost(HostViewModel h)
    {
        if (Config.IsManaged) Config.User.MyCompanyPcs.RemoveAll(n => string.Equals(n, h.Name, StringComparison.OrdinalIgnoreCase));
        else Config.User.Hosts.Remove(h.Config);
        SaveUser();
        Hosts.Remove(h);
        Log($"Removed {h.Name}");
        StatusChanged?.Invoke();
    }

    public void SetRelay(RelayConfig relay)
    {
        if (Config.IsManaged) return;
        Config.User.Relay = relay;
        SaveUser();
        Log("Wake relay saved");
        StatusChanged?.Invoke();
    }

    public void SetMoonlightPath(string path)
    {
        Config.User.MoonlightPath = path;
        SaveUser();
    }

    public void SetCloseToTray(bool on)
    {
        Config.User.CloseToTray = on;
        SaveUser();
    }

    private static MessageBoxResult Ask(string text, MessageBoxButton buttons, MessageBoxImage image) =>
        Owner is { } w
            ? MessageBox.Show(w, text, Installer.DisplayName, buttons, image)
            : MessageBox.Show(text, Installer.DisplayName, buttons, image);

    // ------------------------------------------------------------------ memory

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    /// <summary>Frees the memory the closed window used and hands it back to Windows.</summary>
    public static void TrimMemory()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
        try { SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1); } catch { }
    }
}
