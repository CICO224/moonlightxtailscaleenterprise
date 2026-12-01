using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MoonlightTailscaleEnterprise;

public partial class App : Application
{
    private const string MutexName = @"Local\MoonlightTailscaleEnterprise.Instance";
    private const string ShowEventName = @"Local\MoonlightTailscaleEnterprise.Show";

    private void RunSetup(Func<int> action, string what)
    {
        try { action(); }
        catch (Exception ex)
        {
            MessageBox.Show($"Couldn't {what}:\n{ex.Message}", Installer.DisplayName, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        Shutdown();
    }

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private Forms.NotifyIcon? _tray;
    private AppController? _controller;
    private MainWindow? _main;
    private bool _toldAboutTray;

    public bool IsExiting { get; private set; }

    public static new App Current => (App)Application.Current;

    /// <summary>The main window while it's open; null while the app only lives in the tray.</summary>
    public Window? MainWindowIfOpen => _main;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Built-in installer: "--install" / "--uninstall" (used by Install.cmd and Apps & features).
        if (e.Args.Any(a => a.Equals("--install", StringComparison.OrdinalIgnoreCase)))
        {
            RunSetup(Installer.Install, "install");
            return;
        }
        if (e.Args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            var ok = MessageBox.Show($"Uninstall {Installer.DisplayName}?\n\nYour settings and wake key are kept.",
                Installer.DisplayName, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            if (ok) RunSetup(Installer.Uninstall, "uninstall");
            else Shutdown();
            return;
        }

        _mutex = new Mutex(true, MutexName, out var isFirst);
        if (!isFirst)
        {
            // Already running: ask the existing instance to show its window.
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }

        base.OnStartup(e);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var listener = new Thread(() =>
        {
            while (_showEvent.WaitOne())
            {
                if (IsExiting) return;
                Dispatcher.BeginInvoke(ShowMain);
            }
        }) { IsBackground = true };
        listener.Start();

        AutoStart.Refresh();
        _controller = new AppController();
        CreateTray();

        var startInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        if (!startInTray) ShowMain();
        else
        {
            // First status check, then give back the memory used while starting up.
            _ = _controller.RefreshAsync().ContinueWith(_ =>
                Dispatcher.BeginInvoke(AppController.TrimMemory, DispatcherPriority.ApplicationIdle));
        }
    }

    // ------------------------------------------------------------------ main window

    public void ShowMain()
    {
        if (_controller == null || IsExiting) return;
        if (_main == null)
        {
            _main = new MainWindow(_controller);
            _main.Closed += Main_Closed;
            _controller.WindowOpen = true;
        }
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
        _main.Topmost = true;
        _main.Topmost = false;
        _main.Focus();
    }

    private void Main_Closed(object? sender, EventArgs e)
    {
        if (_main != null) _main.Closed -= Main_Closed;
        _main = null;
        if (_controller != null) _controller.WindowOpen = false;
        if (IsExiting) return;

        if (_controller?.Config.User.CloseToTray != true)
        {
            ExitApp();
            return;
        }
        if (!_toldAboutTray)
        {
            _toldAboutTray = true;
            Notify("Still running", $"{Installer.DisplayName} is in the system tray. Right-click the icon to exit.");
        }
        // Let WPF finish tearing the window down, then release its memory.
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) => { t.Stop(); if (_main == null) AppController.TrimMemory(); };
        t.Start();
    }

    // ------------------------------------------------------------------ tray

    private void CreateTray()
    {
        System.Drawing.Icon? icon = null;
        try
        {
            var stream = GetResourceStream(new Uri("pack://application:,,,/app.ico"))?.Stream;
            if (stream != null) icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
        }
        catch { }

        _tray = new Forms.NotifyIcon
        {
            Icon = icon ?? System.Drawing.SystemIcons.Application,
            Text = Installer.DisplayName,
            Visible = true,
        };
        _tray.MouseUp += (_, a) =>
        {
            if (a.Button == Forms.MouseButtons.Left) ShowMain();
            else if (a.Button == Forms.MouseButtons.Right) ShowTrayMenu();
        };
    }

    public void SetTrayTooltip(string text)
    {
        if (_tray == null) return;
        _tray.Text = text.Length > 63 ? text[..63] : text;
    }

    public void Notify(string title, string message)
    {
        if (_tray == null || (_main?.IsVisible == true && _main.IsActive)) return;
        _tray.ShowBalloonTip(5000, title, message, Forms.ToolTipIcon.None);
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    private void ShowTrayMenu()
    {
        if (_controller == null) return;
        var c = _controller;
        var menu = new ContextMenu();

        var open = new MenuItem { Header = "Open " + Installer.DisplayName, FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => ShowMain();
        menu.Items.Add(open);
        menu.Items.Add(new Separator());

        foreach (var host in c.Hosts)
        {
            var h = host;
            var item = new MenuItem
            {
                Header = h.State == HostState.Online ? $"Stream {h.Config.DefaultApp} on {h.Name}"
                       : h.State == HostState.Waking ? $"{h.Name}: wakingâ€¦"
                       : $"Wake & stream {h.Name}",
                IsEnabled = h.State != HostState.Waking,
            };
            item.Click += (_, _) => c.PrimaryAction(h);
            menu.Items.Add(item);
        }
        if (c.Hosts.Count > 0) menu.Items.Add(new Separator());

        var startup = new MenuItem { Header = "Start with Windows", IsCheckable = true, IsChecked = AutoStart.IsEnabled };
        startup.Click += (_, _) => { AutoStart.Set(startup.IsChecked); _main?.SyncSettings(); };
        menu.Items.Add(startup);

        var exit = new MenuItem { Header = "Exit" };
        exit.Click += (_, _) => ExitApp();
        menu.Items.Add(exit);

        // The menu needs a foreground window so it closes when you click elsewhere.
        // Use the main window if it's open, otherwise a tiny invisible window just for the menu.
        Window? anchor = _main;
        if (anchor == null)
        {
            anchor = new Window
            {
                Width = 0, Height = 0, Left = -10000, Top = -10000,
                WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = true,
                AllowsTransparency = false, ResizeMode = ResizeMode.NoResize,
            };
            anchor.Show();
            var temp = anchor;
            menu.Closed += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                temp.Close();
                if (_main == null) AppController.TrimMemory();
            }, DispatcherPriority.Background);
        }
        SetForegroundWindow(new WindowInteropHelper(anchor).EnsureHandle());
        menu.PlacementTarget = anchor;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    // ------------------------------------------------------------------ exit

    public void ExitApp()
    {
        if (IsExiting) return;
        IsExiting = true;
        _controller?.Stop();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
        _main?.Close();
        _showEvent?.Set();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
