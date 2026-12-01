using System.Collections.Generic;
using Xunit;

namespace MoonlightTailscaleEnterprise.Tests;

public class ValidationTests
{
    [Theory]
    [InlineData("100.64.0.10")]
    [InlineData("fd7a:115c:a1e0::1")]
    [InlineData("office-pc-1")]
    [InlineData("relay.tail1234.ts.net")]
    [InlineData("relay.tail1234.ts.net.")]
    public void IsHost_accepts_ips_and_host_names(string host) => Assert.True(Validation.IsHost(host));

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("-oProxyCommand=calc.exe")]
    [InlineData("relay;calc")]
    [InlineData("relay name")]
    [InlineData("relay`whoami`")]
    [InlineData("user@relay")]
    [InlineData("-relay")]
    public void IsHost_rejects_injection_and_junk(string host) => Assert.False(Validation.IsHost(host));

    [Theory]
    [InlineData("mxt", true)]
    [InlineData("u0_a123", true)]
    [InlineData("_svc", true)]
    [InlineData("-oProxyCommand", false)]
    [InlineData("a b", false)]
    [InlineData("root;id", false)]
    [InlineData("", false)]
    public void IsUser(string user, bool ok) => Assert.Equal(ok, Validation.IsUser(user));

    [Theory]
    [InlineData("OFFICE-PC-1", true)]
    [InlineData("pc.2_b", true)]
    [InlineData("-x", false)]
    [InlineData("pc 1", false)]
    [InlineData("pc;id", false)]
    [InlineData("$(id)", false)]
    [InlineData("", false)]
    public void IsWakeId(string id, bool ok) => Assert.Equal(ok, Validation.IsWakeId(id));

    [Theory]
    [InlineData("", true)]
    [InlineData("ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIFakeKeyFakeKeyFakeKeyFakeKeyFakeKeyFake", true)]
    [InlineData("ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIFake root@relay", true)]
    [InlineData("not a key", false)]
    [InlineData("ssh-ed25519 AAAA\nrelay ssh-rsa BBBB", false)]
    public void IsHostKey(string key, bool ok) => Assert.Equal(ok, Validation.IsHostKey(key));

    [Fact]
    public void ValidateHost_requires_valid_fields()
    {
        var good = new HostConfig { Name = "Office PC 1", Address = "100.64.0.11", Apps = new() { "Desktop" }, WakeId = "OFFICE-PC-1" };
        Assert.Empty(Validation.ValidateHost(good));

        // Name with spaces needs an explicit wake ID.
        var noWakeId = good.Clone();
        noWakeId.WakeId = "";
        Assert.NotEmpty(Validation.ValidateHost(noWakeId));

        var badApp = good.Clone();
        badApp.Apps = new List<string> { "--help" };
        Assert.NotEmpty(Validation.ValidateHost(badApp));

        var badAddress = good.Clone();
        badAddress.Address = "100.64.0.11; calc";
        Assert.NotEmpty(Validation.ValidateHost(badAddress));
    }

    [Fact]
    public void ValidateRelay_checks_every_field()
    {
        Assert.Empty(Validation.ValidateRelay(new RelayConfig { Host = "relay", Port = 22, User = "mxt" }));
        Assert.Equal(4, Validation.ValidateRelay(new RelayConfig { Host = "-x", Port = 0, User = "a b", HostKey = "junk" }).Count);
    }

    [Theory]
    [InlineData("Office PC 1", "Office-PC-1")]
    [InlineData("  OFFICE_PC7 ", "OFFICE_PC7")]
    [InlineData("--weird//name--", "weird-name")]
    [InlineData("!!!", "pc")]
    public void SuggestWakeId_produces_valid_ids(string name, string expected)
    {
        var id = Validation.SuggestWakeId(name);
        Assert.Equal(expected, id);
        Assert.True(Validation.IsWakeId(id));
    }
}
