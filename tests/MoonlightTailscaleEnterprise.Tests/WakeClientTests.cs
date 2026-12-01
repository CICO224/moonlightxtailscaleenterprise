using System;
using System.Linq;
using Xunit;

namespace MoonlightTailscaleEnterprise.Tests;

public class WakeClientTests
{
    private static readonly RelayConfig Relay = new() { Host = "relay.tail1234.ts.net", Port = 2222, User = "mxt" };

    [Fact]
    public void BuildArgs_hardens_ssh_and_puts_destination_after_double_dash()
    {
        var args = WakeClient.BuildArgs(Relay, "wake OFFICE-PC-1", @"C:\k\wake", @"C:\k\known_hosts");

        Assert.Equal(new[] { "-F", "none" }, args.Take(2));
        Assert.Contains("BatchMode=yes", args);
        Assert.Contains("IdentitiesOnly=yes", args);
        Assert.Contains("PasswordAuthentication=no", args);
        Assert.Contains("ClearAllForwardings=yes", args);
        Assert.Contains("StrictHostKeyChecking=accept-new", args);
        Assert.Contains(@"UserKnownHostsFile=C:\k\known_hosts", args);

        var dd = args.IndexOf("--");
        Assert.Equal("relay.tail1234.ts.net", args[dd + 1]);
        Assert.Equal("wake OFFICE-PC-1", args[^1]);
        Assert.Equal(dd + 3, args.Count);
        Assert.Equal("2222", args[args.IndexOf("-p") + 1]);
        Assert.Equal("mxt", args[args.IndexOf("-l") + 1]);
    }

    [Fact]
    public void BuildArgs_pins_host_key_when_provided()
    {
        var pinned = Relay.Clone();
        pinned.HostKey = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIFake";
        var args = WakeClient.BuildArgs(pinned, "ping", "k", "kh");
        Assert.Contains("StrictHostKeyChecking=yes", args);
    }

    [Theory]
    [InlineData("-oProxyCommand=calc", 22, "mxt")]
    [InlineData("relay", 22, "-oProxyCommand=calc")]
    [InlineData("relay", 70000, "mxt")]
    public void BuildArgs_rejects_invalid_relay(string host, int port, string user)
    {
        var bad = new RelayConfig { Host = host, Port = port, User = user };
        Assert.Throws<ArgumentException>(() => WakeClient.BuildArgs(bad, "ping", "k", "kh"));
    }

    [Fact]
    public void AccessLine_restricts_key_to_listed_ids()
    {
        var line = WakeClient.AccessLine(new[] { "PC-1", "PC-2", "PC-1", "bad id;rm" }, "ssh-ed25519 AAAAKEY mxt-wake alice@LAPTOP");
        Assert.Equal("restrict,command=\"/usr/local/bin/mxt-wake PC-1 PC-2\" ssh-ed25519 AAAAKEY mxt-wake alice@LAPTOP", line);
    }

    [Fact]
    public void AccessLine_requires_at_least_one_valid_id() =>
        Assert.Throws<ArgumentException>(() => WakeClient.AccessLine(new[] { "bad id" }, "ssh-ed25519 AAAA"));

    [Theory]
    [InlineData(0, "", WakeOutcome.Sent)]
    [InlineData(3, "may not wake", WakeOutcome.NotAllowed)]
    [InlineData(4, "unknown PC", WakeOutcome.UnknownPc)]
    [InlineData(255, "mxt@relay: Permission denied (publickey).", WakeOutcome.AuthFailed)]
    [InlineData(255, "Host key verification failed.", WakeOutcome.AuthFailed)]
    [InlineData(255, "ssh: connect to host relay port 22: Connection timed out", WakeOutcome.Unreachable)]
    [InlineData(-1, "Timed out", WakeOutcome.Unreachable)]
    [InlineData(5, "relay misconfigured", WakeOutcome.Error)]
    public void Classify_maps_exit_codes(int code, string stderr, WakeOutcome expected) =>
        Assert.Equal(expected, WakeClient.Classify(new ProcResult(code, "", stderr)).Outcome);
}
