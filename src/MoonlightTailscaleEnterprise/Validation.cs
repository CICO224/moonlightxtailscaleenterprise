using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace MoonlightTailscaleEnterprise;

/// <summary>
/// Strict checks for every value that reaches a command line (ssh, Moonlight). Values are always
/// passed as separate arguments (never through a shell), and these rules additionally stop option
/// injection (a value starting with '-') and anything outside the expected character set.
/// </summary>
public static partial class Validation
{
    // RFC 1123 host name / MagicDNS name, optional trailing dot.
    [GeneratedRegex(@"^(?=.{1,253}\.?$)[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*\.?$")]
    private static partial Regex HostNameRegex();

    // Unix user name (also accepts Termux-style names such as u0_a123).
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.-]{0,31}$")]
    private static partial Regex UserRegex();

    // Identifier the relay knows a PC by.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$")]
    private static partial Regex WakeIdRegex();

    // "ssh-ed25519 AAAA..." style public host key (type + base64, optional comment ignored).
    [GeneratedRegex(@"^(ssh-ed25519|ecdsa-sha2-nistp(256|384|521)|ssh-rsa) [A-Za-z0-9+/]+={0,3}( [^\r\n]*)?$")]
    private static partial Regex HostKeyRegex();

    public static bool IsHost(string? s) =>
        !string.IsNullOrWhiteSpace(s) && s.Length <= 253 &&
        (IPAddress.TryParse(s, out _) || HostNameRegex().IsMatch(s));

    public static bool IsUser(string? s) => s != null && UserRegex().IsMatch(s);

    public static bool IsWakeId(string? s) => s != null && WakeIdRegex().IsMatch(s);

    public static bool IsPort(int p) => p is > 0 and <= 65535;

    public static bool IsHostKey(string? s) => string.IsNullOrEmpty(s) || HostKeyRegex().IsMatch(s.Trim());

    /// <summary>Free text shown/passed to Moonlight: printable, no control characters, not an option.</summary>
    public static bool IsDisplayName(string? s, int max = 64) =>
        !string.IsNullOrWhiteSpace(s) && s.Length <= max && !s.StartsWith('-') && s.All(c => !char.IsControl(c));

    public static List<string> ValidateRelay(RelayConfig r)
    {
        var e = new List<string>();
        if (!IsHost(r.Host)) e.Add("host must be an IP address or host name");
        if (!IsPort(r.Port)) e.Add("port must be 1-65535");
        if (!IsUser(r.User)) e.Add("user must be a plain user name (letters, digits, _ . -)");
        if (!IsHostKey(r.HostKey)) e.Add("hostKey must look like 'ssh-ed25519 AAAA...'");
        return e;
    }

    public static List<string> ValidateHost(HostConfig h)
    {
        var e = new List<string>();
        if (!IsDisplayName(h.Name)) e.Add("name is required (max 64 characters, can't start with '-')");
        if (!IsHost(h.Address)) e.Add("address must be a Tailscale IP or host name");
        if (h.Apps == null || h.Apps.Count == 0) e.Add("at least one app is required");
        else if (h.Apps.Any(a => !IsDisplayName(a, 100))) e.Add("app names can't be empty, start with '-' or contain control characters");
        if (!IsWakeId(h.EffectiveWakeId)) e.Add("wake ID must be letters, digits, _ . - (set one explicitly if the name has spaces)");
        return e;
    }

    /// <summary>Suggests a relay-safe wake ID from a Moonlight PC name ("Office PC 1" → "Office-PC-1").</summary>
    public static string SuggestWakeId(string name)
    {
        var s = Regex.Replace(name.Trim(), @"[^A-Za-z0-9_.-]+", "-").Trim('-', '.', '_');
        if (s.Length > 64) s = s[..64];
        return s.Length == 0 ? "pc" : s;
    }
}
