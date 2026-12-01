using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoonlightTailscaleEnterprise;

/// <summary>A PC that can be woken and streamed from.</summary>
public sealed class HostConfig
{
    /// <summary>Name exactly as Moonlight shows it (passed to <c>Moonlight.exe stream</c>).</summary>
    public string Name { get; set; } = "";
    /// <summary>Tailscale IP or MagicDNS name, used for status checks.</summary>
    public string Address { get; set; } = "";
    public List<string> Apps { get; set; } = new() { "Desktop" };
    public string DefaultApp { get; set; } = "Desktop";
    /// <summary>Identifier the wake relay knows this PC by (its line in pcs.conf). Defaults to <see cref="Name"/>.</summary>
    public string WakeId { get; set; } = "";

    [JsonIgnore] public string EffectiveWakeId => string.IsNullOrWhiteSpace(WakeId) ? Name : WakeId;

    public HostConfig Clone() => new()
    {
        Name = Name, Address = Address, Apps = new List<string>(Apps),
        DefaultApp = DefaultApp, WakeId = WakeId,
    };
}

/// <summary>The always-on box in the office that sends Wake-on-LAN packets.</summary>
public sealed class RelayConfig
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 22;
    public string User { get; set; } = "mxt";
    /// <summary>Optional pinned host key ("ssh-ed25519 AAAA..."). When set, ssh refuses any other key.</summary>
    public string HostKey { get; set; } = "";

    [JsonIgnore] public bool IsConfigured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(User);

    public RelayConfig Clone() => new() { Host = Host, Port = Port, User = User, HostKey = HostKey };
}

/// <summary>Per-user settings, stored in %APPDATA%.</summary>
public sealed class UserConfig
{
    public string MoonlightPath { get; set; } = @"C:\Program Files\Moonlight Game Streaming\Moonlight.exe";
    public int RefreshSeconds { get; set; } = 5;
    public int WakeTimeoutSeconds { get; set; } = 180;
    public bool CloseToTray { get; set; } = true;
    /// <summary>Relay used when no company config is present.</summary>
    public RelayConfig Relay { get; set; } = new();
    /// <summary>PCs added by the user (personal mode only).</summary>
    public List<HostConfig> Hosts { get; set; } = new();
    /// <summary>Company mode: names of catalog PCs this user has added to their list.</summary>
    public List<string> MyCompanyPcs { get; set; } = new();
}

/// <summary>
/// Admin-provided settings. Loaded from %ProgramData%\MoonlightTailscaleEnterprise\company.json
/// (writable by administrators only), so employees can't change the relay or PC catalog.
/// </summary>
public sealed class CompanyConfig
{
    public string CompanyName { get; set; } = "";
    public RelayConfig Relay { get; set; } = new();
    public List<HostConfig> Pcs { get; set; } = new();
    public string? MoonlightPath { get; set; }
    public int? WakeTimeoutSeconds { get; set; }
}

/// <summary>What the app actually uses: user settings combined with the company's, if any.</summary>
public sealed class EffectiveConfig
{
    public required UserConfig User { get; init; }
    public CompanyConfig? Company { get; init; }
    public string? CompanySource { get; init; }

    public bool IsManaged => Company != null;
    public RelayConfig Relay => Company?.Relay ?? User.Relay;
    public string MoonlightPath => Company?.MoonlightPath is { Length: > 0 } p ? p : User.MoonlightPath;
    public int WakeTimeoutSeconds => Company?.WakeTimeoutSeconds ?? User.WakeTimeoutSeconds;

    /// <summary>The PCs shown in the app.</summary>
    public List<HostConfig> Hosts => Company == null
        ? User.Hosts
        : User.MyCompanyPcs
            .Select(n => Company.Pcs.FirstOrDefault(p => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase)))
            .Where(p => p != null).Select(p => p!).ToList();

    public static EffectiveConfig Combine(UserConfig user, CompanyConfig? company, string? companySource = null) =>
        new() { User = user, Company = company, CompanySource = companySource };
}

public static class ConfigStore
{
    public const string AppFolderName = "MoonlightTailscaleEnterprise";

    public static string UserFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppFolderName);

    public static string UserFile { get; } = Path.Combine(UserFolder, "config.json");

    /// <summary>Machine-wide, admin-only location for the company config.</summary>
    public static string CompanyFile { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppFolderName, "company.json");

    /// <summary>Per-machine local data (wake key, known_hosts).</summary>
    public static string LocalFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName);

    internal static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static EffectiveConfig Load()
    {
        var user = LoadUser();
        var (company, source) = LoadCompany();
        return EffectiveConfig.Combine(user, company, source);
    }

    public static UserConfig LoadUser()
    {
        try
        {
            if (File.Exists(UserFile))
            {
                var cfg = ParseUser(File.ReadAllText(UserFile));
                if (cfg != null) return cfg;
            }
        }
        catch
        {
            try { File.Copy(UserFile, UserFile + ".bak", true); } catch { }
        }
        var fresh = new UserConfig();
        SaveUser(fresh);
        return fresh;
    }

    /// <summary>
    /// Company config: %ProgramData% first (tamper-resistant), then next to the exe (convenient, but
    /// editable by the user, so only use that for small, trusted setups).
    /// </summary>
    public static (CompanyConfig? Config, string? Source) LoadCompany()
    {
        var candidates = new[] { CompanyFile, Path.Combine(AppContext.BaseDirectory, "company.json") };
        foreach (var path in candidates)
        {
            try
            {
                if (!File.Exists(path)) continue;
                var c = ParseCompany(File.ReadAllText(path), out var errors);
                if (c != null && errors.Count == 0) return (c, path);
            }
            catch { }
        }
        return (null, null);
    }

    public static void SaveUser(UserConfig cfg)
    {
        Directory.CreateDirectory(UserFolder);
        File.WriteAllText(UserFile, JsonSerializer.Serialize(cfg, Options));
    }

    public static UserConfig? ParseUser(string json)
    {
        var cfg = JsonSerializer.Deserialize<UserConfig>(json, Options);
        if (cfg == null) return null;
        cfg.Relay ??= new RelayConfig();
        cfg.Hosts ??= new();
        cfg.MyCompanyPcs ??= new();
        if (cfg.RefreshSeconds < 2) cfg.RefreshSeconds = 5;
        if (cfg.WakeTimeoutSeconds < 20) cfg.WakeTimeoutSeconds = 180;
        // Drop anything that wouldn't pass validation (e.g. a hand-edited file).
        cfg.Hosts = cfg.Hosts.Where(h => Validation.ValidateHost(h).Count == 0).Select(Normalize).ToList();
        if (cfg.Relay.IsConfigured && Validation.ValidateRelay(cfg.Relay).Count > 0) cfg.Relay = new RelayConfig();
        return cfg;
    }

    /// <summary>Parses a company config. Invalid entries are reported in <paramref name="errors"/>.</summary>
    public static CompanyConfig? ParseCompany(string json, out List<string> errors)
    {
        errors = new();
        var c = JsonSerializer.Deserialize<CompanyConfig>(json, Options);
        if (c == null) { errors.Add("company.json is empty"); return null; }
        c.Relay ??= new RelayConfig();
        c.Pcs ??= new();
        errors.AddRange(Validation.ValidateRelay(c.Relay).Select(e => "relay: " + e));
        foreach (var pc in c.Pcs)
            errors.AddRange(Validation.ValidateHost(pc).Select(e => $"pc '{pc.Name}': " + e));
        var dupes = c.Pcs.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key);
        errors.AddRange(dupes.Select(d => $"pc '{d}' is listed more than once"));
        c.Pcs = c.Pcs.Select(Normalize).ToList();
        return c;
    }

    private static HostConfig Normalize(HostConfig h)
    {
        if (h.Apps == null || h.Apps.Count == 0) h.Apps = new() { "Desktop" };
        if (string.IsNullOrWhiteSpace(h.DefaultApp) || !h.Apps.Contains(h.DefaultApp)) h.DefaultApp = h.Apps[0];
        return h;
    }
}
