using System.Linq;
using Xunit;

namespace MoonlightTailscaleEnterprise.Tests;

public class ConfigTests
{
    private const string Company = """
    {
      // comments are allowed
      "companyName": "Acme",
      "relay": { "host": "wake-relay", "port": 22, "user": "mxt", "hostKey": "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIFake" },
      "pcs": [
        { "name": "Office PC 1", "address": "100.64.0.11", "apps": ["Desktop", "Steam Big Picture"], "wakeId": "OFFICE-PC-1" },
        { "name": "OFFICE-PC-2", "address": "100.64.0.12" },
      ]
    }
    """;

    [Fact]
    public void ParseCompany_accepts_valid_config_and_fills_defaults()
    {
        var c = ConfigStore.ParseCompany(Company, out var errors);
        Assert.Empty(errors);
        Assert.NotNull(c);
        Assert.Equal("Acme", c!.CompanyName);
        Assert.Equal("Desktop", c.Pcs[0].DefaultApp);
        Assert.Equal("OFFICE-PC-2", c.Pcs[1].EffectiveWakeId);
        Assert.Equal(new[] { "Desktop" }, c.Pcs[1].Apps);
    }

    [Fact]
    public void Shipped_example_company_config_is_valid_once_host_key_is_filled_in()
    {
        var dir = System.AppContext.BaseDirectory;
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "docs", "company.example.json")))
            dir = System.IO.Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var json = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "docs", "company.example.json"))
            .Replace("AAAAC3NzaC1lZDI1NTE5AAAA...replace-me", "AAAAC3NzaC1lZDI1NTE5AAAAIFake");
        var c = ConfigStore.ParseCompany(json, out var errors);
        Assert.Empty(errors);
        Assert.Equal(2, c!.Pcs.Count);
    }

    [Fact]
    public void ParseCompany_reports_bad_relay_bad_pcs_and_duplicates()
    {
        const string bad = """
        { "relay": { "host": "-oProxyCommand=calc", "user": "mxt" },
          "pcs": [ { "name": "PC", "address": "1.2.3.4; calc" }, { "name": "pc", "address": "100.64.0.1" } ] }
        """;
        ConfigStore.ParseCompany(bad, out var errors);
        Assert.Contains(errors, e => e.StartsWith("relay:"));
        Assert.Contains(errors, e => e.Contains("address"));
        Assert.Contains(errors, e => e.Contains("more than once"));
    }

    [Fact]
    public void ParseUser_drops_invalid_hosts_and_relay()
    {
        const string json = """
        { "relay": { "host": "relay;calc", "user": "mxt" },
          "hosts": [ { "name": "Good", "address": "100.64.0.11" }, { "name": "-bad", "address": "100.64.0.12" } ],
          "refreshSeconds": 0 }
        """;
        var u = ConfigStore.ParseUser(json)!;
        Assert.Single(u.Hosts);
        Assert.Equal("Good", u.Hosts[0].Name);
        Assert.False(u.Relay.IsConfigured);
        Assert.Equal(5, u.RefreshSeconds);
    }

    [Fact]
    public void Effective_config_in_company_mode_uses_company_relay_and_selected_pcs()
    {
        var company = ConfigStore.ParseCompany(Company, out _)!;
        var user = new UserConfig
        {
            Relay = new RelayConfig { Host = "my-own-relay", User = "me" },
            MyCompanyPcs = new() { "office-pc-2", "Deleted PC" },
        };
        var eff = EffectiveConfig.Combine(user, company);

        Assert.True(eff.IsManaged);
        Assert.Equal("wake-relay", eff.Relay.Host);
        Assert.Equal(new[] { "OFFICE-PC-2" }, eff.Hosts.Select(h => h.Name));
    }

    [Fact]
    public void Effective_config_in_personal_mode_uses_user_settings()
    {
        var user = new UserConfig
        {
            Relay = new RelayConfig { Host = "my-relay", User = "me" },
            Hosts = new() { new HostConfig { Name = "Home PC", Address = "100.64.0.30", WakeId = "home" } },
        };
        var eff = EffectiveConfig.Combine(user, null);
        Assert.False(eff.IsManaged);
        Assert.Equal("my-relay", eff.Relay.Host);
        Assert.Single(eff.Hosts);
    }
}
