using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MoonlightTailscaleEnterprise;

public sealed record PeerInfo(
    string HostName, string DnsName, bool Online, string Os, string LastSeen,
    string Relay, string CurAddr, IReadOnlyList<string> Ips);

public sealed class TailscaleStatus
{
    public bool Installed { get; init; }
    public string BackendState { get; init; } = "Unknown";
    public bool Connected => BackendState == "Running";
    public string SelfName { get; init; } = "";
    public string SelfIp { get; init; } = "";
    public string Tailnet { get; init; } = "";
    public List<PeerInfo> Peers { get; init; } = new();

    public PeerInfo? FindPeer(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        return Peers.FirstOrDefault(p => p.Ips.Contains(address))
            ?? Peers.FirstOrDefault(p =>
                string.Equals(p.HostName, address, StringComparison.OrdinalIgnoreCase) ||
                p.DnsName.TrimEnd('.').StartsWith(address.TrimEnd('.'), StringComparison.OrdinalIgnoreCase));
    }
}

public sealed record ProcResult(int ExitCode, string StdOut, string StdErr)
{
    public string Output => (StdOut + StdErr).Trim();
}

public static class Proc
{
    /// <summary>Runs a program directly (no shell); every argument is passed as-is.</summary>
    public static async Task<ProcResult> RunAsync(string file, IEnumerable<string> args, int timeoutMs = 20000)
    {
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        try { p.Start(); }
        catch (Exception ex) { return new ProcResult(-2, "", ex.Message); }
        p.StandardInput.Close(); // never let a child wait for keyboard input
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            return new ProcResult(-1, "", "Timed out");
        }
        return new ProcResult(p.ExitCode, await outTask, await errTask);
    }
}

public static class Net
{
    public static async Task<bool> TcpOpenAsync(string host, int port, int timeoutMs)
    {
        if (!Validation.IsHost(host)) return false;
        using var client = new TcpClient();
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            await client.ConnectAsync(host, port, cts.Token);
            return client.Connected;
        }
        catch { return false; }
    }
}

public static class Tailscale
{
    public static string? ExePath
    {
        get
        {
            var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe");
            return File.Exists(p) ? p : null;
        }
    }

    public static async Task<TailscaleStatus> GetStatusAsync()
    {
        var exe = ExePath;
        if (exe == null) return new TailscaleStatus { Installed = false, BackendState = "NotInstalled" };
        var r = await Proc.RunAsync(exe, new[] { "status", "--json" }, 8000);
        return ParseStatus(r.StdOut);
    }

    /// <summary>Parses <c>tailscale status --json</c>. Never throws.</summary>
    public static TailscaleStatus ParseStatus(string json)
    {
        try
        {
            var start = json.IndexOf('{');
            if (start < 0) return new TailscaleStatus { Installed = true, BackendState = "NotRunning" };
            using var doc = JsonDocument.Parse(json[start..]);
            var root = doc.RootElement;
            static string Str(JsonElement e, string name) =>
                e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            static List<string> Ips(JsonElement e) =>
                e.TryGetProperty("TailscaleIPs", out var v) && v.ValueKind == JsonValueKind.Array
                    ? v.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : new();

            string selfName = "", selfIp = "", tailnet = "";
            if (root.TryGetProperty("Self", out var self) && self.ValueKind == JsonValueKind.Object)
            {
                selfName = Str(self, "HostName");
                selfIp = Ips(self).FirstOrDefault() ?? "";
            }
            if (root.TryGetProperty("CurrentTailnet", out var tn) && tn.ValueKind == JsonValueKind.Object)
                tailnet = Str(tn, "Name");

            var peers = new List<PeerInfo>();
            if (root.TryGetProperty("Peer", out var peerObj) && peerObj.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in peerObj.EnumerateObject())
                {
                    var p = prop.Value;
                    peers.Add(new PeerInfo(
                        Str(p, "HostName"), Str(p, "DNSName"),
                        p.TryGetProperty("Online", out var on) && on.ValueKind == JsonValueKind.True,
                        Str(p, "OS"), Str(p, "LastSeen"), Str(p, "Relay"), Str(p, "CurAddr"), Ips(p)));
                }
            }
            return new TailscaleStatus
            {
                Installed = true, BackendState = Str(root, "BackendState"),
                SelfName = selfName, SelfIp = selfIp, Tailnet = tailnet, Peers = peers,
            };
        }
        catch
        {
            return new TailscaleStatus { Installed = true, BackendState = "Error" };
        }
    }

    /// <summary>Opens the Tailscale app so the user can sign in or connect (no settings are changed from here).</summary>
    public static void OpenGui()
    {
        var gui = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale-ipn.exe");
        if (File.Exists(gui)) Process.Start(new ProcessStartInfo(gui) { UseShellExecute = true });
    }

    public static Task<ProcResult> PingAsync(string address) =>
        ExePath is { } exe && Validation.IsHost(address)
            ? Proc.RunAsync(exe, new[] { "ping", "-c", "3", "--timeout", "3s", address }, 25000)
            : Task.FromResult(new ProcResult(-1, "", "Tailscale not installed or invalid address"));
}

public static class Moonlight
{
    public const int SunshinePort = 47989;

    public static void Stream(string moonlightPath, HostConfig host, string app)
    {
        if (!Validation.IsDisplayName(host.Name) || !Validation.IsDisplayName(app, 100))
            throw new ArgumentException("Invalid PC or app name");
        var psi = new ProcessStartInfo(moonlightPath) { UseShellExecute = false };
        psi.ArgumentList.Add("stream");
        psi.ArgumentList.Add(host.Name);
        psi.ArgumentList.Add(app);
        Process.Start(psi);
    }

    public static void Open(string moonlightPath) =>
        Process.Start(new ProcessStartInfo(moonlightPath) { UseShellExecute = true });

    /// <summary>Hosts paired in Moonlight (name, address), read from its registry settings. Only names and addresses are read.</summary>
    public static List<(string Name, string Address)> PairedHosts()
    {
        var list = new List<(string, string)>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Moonlight Game Streaming Project\Moonlight\hosts");
            if (key == null) return list;
            foreach (var sub in key.GetSubKeyNames())
            {
                using var h = key.OpenSubKey(sub);
                var name = h?.GetValue("hostname") as string;
                if (string.IsNullOrWhiteSpace(name)) continue;
                var addr = h!.GetValue("manualaddress") as string;
                if (string.IsNullOrWhiteSpace(addr)) addr = h.GetValue("localaddress") as string;
                list.Add((name!, addr ?? ""));
            }
        }
        catch { }
        return list;
    }

    public static List<string> AppsFor(string hostName)
    {
        var apps = new List<string>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Moonlight Game Streaming Project\Moonlight\hosts");
            if (key == null) return apps;
            foreach (var sub in key.GetSubKeyNames())
            {
                using var h = key.OpenSubKey(sub);
                if (!string.Equals(h?.GetValue("hostname") as string, hostName, StringComparison.OrdinalIgnoreCase)) continue;
                using var appsKey = h!.OpenSubKey("apps");
                if (appsKey == null) break;
                foreach (var a in appsKey.GetSubKeyNames())
                {
                    using var ak = appsKey.OpenSubKey(a);
                    if (ak?.GetValue("name") is string n && Validation.IsDisplayName(n, 100)) apps.Add(n);
                }
                break;
            }
        }
        catch { }
        return apps;
    }
}

public enum WakeOutcome { Sent, NotAllowed, UnknownPc, AuthFailed, Unreachable, NoKey, NotConfigured, Error }

public sealed record WakeResult(WakeOutcome Outcome, string Detail)
{
    public bool Ok => Outcome == WakeOutcome.Sent;

    public string Message => Outcome switch
    {
        WakeOutcome.Sent => "Wake signal sent",
        WakeOutcome.NotAllowed => "The relay says this key isn't allowed to wake that PC. Ask your admin to add it.",
        WakeOutcome.UnknownPc => "The relay doesn't know this PC's wake ID. Ask your admin to add it to pcs.conf.",
        WakeOutcome.AuthFailed => "The relay didn't accept this device's wake key. Send your access request to your admin.",
        WakeOutcome.Unreachable => "Couldn't reach the wake relay. Check Tailscale and that the relay is online.",
        WakeOutcome.NoKey => "This device has no wake key yet. Create one under Settings › Wake key.",
        WakeOutcome.NotConfigured => "No wake relay is set up. Add one under Settings › Wake relay.",
        _ => "Wake failed: " + Detail,
    };
}

/// <summary>
/// Talks to the wake relay over ssh with a dedicated key. The relay pins each key to a forced
/// command, so the only things a client can ask for are "wake &lt;id&gt;" and "ping".
/// </summary>
public static class WakeClient
{
    public static string KeyFolder => Path.Combine(ConfigStore.LocalFolder, "keys");
    public static string KeyPath => Path.Combine(KeyFolder, "wake_ed25519");
    public static string PublicKeyPath => KeyPath + ".pub";
    public static string KnownHostsPath => Path.Combine(ConfigStore.LocalFolder, "known_hosts");

    public static bool HasKey => File.Exists(KeyPath) && File.Exists(PublicKeyPath);

    public static string? PublicKey => HasKey ? File.ReadAllText(PublicKeyPath).Trim() : null;

    public static string SshExe =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH", "ssh.exe") is var p && File.Exists(p) ? p : "ssh.exe";

    private static string SshKeygenExe =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH", "ssh-keygen.exe") is var p && File.Exists(p) ? p : "ssh-keygen.exe";

    /// <summary>Creates the dedicated wake key (ed25519). It is only ever used for the relay.</summary>
    public static async Task<ProcResult> CreateKeyAsync()
    {
        if (HasKey) return new ProcResult(0, "exists", "");
        Directory.CreateDirectory(KeyFolder);
        var comment = $"mxt-wake {Sanitize(Environment.UserName)}@{Sanitize(Environment.MachineName)}";
        // No passphrase: the relay restricts this key to "wake <allowed PCs>" and nothing else,
        // so a stolen copy can at most wake those PCs (see SECURITY.md).
        return await Proc.RunAsync(SshKeygenExe, new[] { "-q", "-t", "ed25519", "-N", "", "-C", comment, "-f", KeyPath }, 15000);
    }

    private static string Sanitize(string s) => new(s.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').ToArray());

    /// <summary>The authorized_keys line an admin adds on the relay to let this device wake <paramref name="wakeIds"/>.</summary>
    public static string AccessLine(IEnumerable<string> wakeIds, string publicKey, string command = "/usr/local/bin/mxt-wake")
    {
        var ids = wakeIds.Where(Validation.IsWakeId).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) throw new ArgumentException("No valid wake IDs");
        return $"restrict,command=\"{command} {string.Join(' ', ids)}\" {publicKey.Trim()}";
    }

    /// <summary>Builds the ssh argument list. Every value is validated, and no user or system ssh config is read.</summary>
    public static List<string> BuildArgs(RelayConfig relay, string remoteCommand, string keyPath, string knownHostsPath)
    {
        var errors = Validation.ValidateRelay(relay);
        if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors));
        var pinned = !string.IsNullOrWhiteSpace(relay.HostKey);
        return new List<string>
        {
            "-F", "none",                                   // ignore ~/.ssh/config (no ProxyCommand etc.)
            "-i", keyPath,
            "-o", "IdentitiesOnly=yes",                     // only offer the wake key
            "-o", "IdentityAgent=none",
            "-o", "BatchMode=yes",                          // never prompt
            "-o", "PasswordAuthentication=no",
            "-o", "KbdInteractiveAuthentication=no",
            "-o", "ConnectTimeout=8",
            "-o", "UserKnownHostsFile=" + knownHostsPath,
            "-o", "GlobalKnownHostsFile=none",
            "-o", "StrictHostKeyChecking=" + (pinned ? "yes" : "accept-new"),
            "-o", "ClearAllForwardings=yes",
            "-o", "RequestTTY=no",
            "-p", relay.Port.ToString(),
            "-l", relay.User,
            "--", relay.Host,
            remoteCommand,
        };
    }

    /// <summary>Writes the pinned relay host key (if the admin provided one) to our own known_hosts file.</summary>
    private static void PrepareKnownHosts(RelayConfig relay)
    {
        Directory.CreateDirectory(ConfigStore.LocalFolder);
        if (string.IsNullOrWhiteSpace(relay.HostKey)) return;
        var hostPattern = relay.Port == 22 ? relay.Host : $"[{relay.Host}]:{relay.Port}";
        var parts = relay.HostKey.Trim().Split(' ');
        File.WriteAllText(KnownHostsPath, $"{hostPattern} {parts[0]} {parts[1]}\n");
    }

    public static Task<WakeResult> WakeAsync(RelayConfig relay, string wakeId) =>
        Validation.IsWakeId(wakeId)
            ? RunAsync(relay, "wake " + wakeId)
            : Task.FromResult(new WakeResult(WakeOutcome.Error, "invalid wake ID"));

    /// <summary>Checks that the relay is reachable and accepts this device's key.</summary>
    public static Task<WakeResult> PingAsync(RelayConfig relay) => RunAsync(relay, "ping");

    private static async Task<WakeResult> RunAsync(RelayConfig relay, string command)
    {
        if (!relay.IsConfigured) return new WakeResult(WakeOutcome.NotConfigured, "");
        if (!HasKey) return new WakeResult(WakeOutcome.NoKey, "");
        List<string> args;
        try
        {
            PrepareKnownHosts(relay);
            args = BuildArgs(relay, command, KeyPath, KnownHostsPath);
        }
        catch (Exception ex) { return new WakeResult(WakeOutcome.Error, ex.Message); }

        var r = await Proc.RunAsync(SshExe, args, 25000);
        return Classify(r);
    }

    /// <summary>Maps ssh / relay exit codes to outcomes (relay script: 0 ok, 3 not allowed, 4 unknown PC).</summary>
    public static WakeResult Classify(ProcResult r)
    {
        var text = r.Output;
        return r.ExitCode switch
        {
            0 => new WakeResult(WakeOutcome.Sent, text),
            3 => new WakeResult(WakeOutcome.NotAllowed, text),
            4 => new WakeResult(WakeOutcome.UnknownPc, text),
            255 when text.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)
                  || text.Contains("Host key verification failed", StringComparison.OrdinalIgnoreCase)
                  || text.Contains("REMOTE HOST IDENTIFICATION HAS CHANGED", StringComparison.OrdinalIgnoreCase)
                => new WakeResult(WakeOutcome.AuthFailed, text),
            255 or -1 => new WakeResult(WakeOutcome.Unreachable, text),
            _ => new WakeResult(WakeOutcome.Error, string.IsNullOrEmpty(text) ? $"exit code {r.ExitCode}" : text),
        };
    }
}

public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MoonlightTailscaleEnterprise";

    public static string Command => $"\"{Environment.ProcessPath}\" --tray";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) k.SetValue(ValueName, Command);
        else k.DeleteValue(ValueName, false);
    }

    /// <summary>Keeps the Run entry pointing at the current exe if the app was moved.</summary>
    public static void Refresh()
    {
        if (IsEnabled) Set(true);
    }
}
