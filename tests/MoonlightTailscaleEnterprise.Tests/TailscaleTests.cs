using Xunit;

namespace MoonlightTailscaleEnterprise.Tests;

public class TailscaleTests
{
    private const string Sample = """
    {
      "BackendState": "Running",
      "CurrentTailnet": { "Name": "example.com" },
      "Self": { "HostName": "LAPTOP-1", "TailscaleIPs": ["100.64.0.5", "fd7a::5"] },
      "Peer": {
        "nodekey:aaa": { "HostName": "OFFICE-PC-1", "DNSName": "office-pc-1.tail1234.ts.net.", "Online": true,
                         "OS": "windows", "TailscaleIPs": ["100.64.0.11"], "CurAddr": "192.168.1.11:41641", "Relay": "fra" },
        "nodekey:bbb": { "HostName": "wake-relay", "DNSName": "wake-relay.tail1234.ts.net.", "Online": false,
                         "OS": "linux", "TailscaleIPs": ["100.64.0.20"], "CurAddr": "", "Relay": "fra" }
      }
    }
    """;

    [Fact]
    public void ParseStatus_reads_self_peers_and_state()
    {
        var s = Tailscale.ParseStatus(Sample);
        Assert.True(s.Connected);
        Assert.Equal("LAPTOP-1", s.SelfName);
        Assert.Equal("100.64.0.5", s.SelfIp);
        Assert.Equal("example.com", s.Tailnet);
        Assert.Equal(2, s.Peers.Count);
    }

    [Theory]
    [InlineData("100.64.0.11", "OFFICE-PC-1")]
    [InlineData("office-pc-1", "OFFICE-PC-1")]
    [InlineData("office-pc-1.tail1234.ts.net", "OFFICE-PC-1")]
    [InlineData("wake-relay", "wake-relay")]
    public void FindPeer_matches_ip_host_name_and_magicdns(string address, string expected) =>
        Assert.Equal(expected, Tailscale.ParseStatus(Sample).FindPeer(address)?.HostName);

    [Fact]
    public void FindPeer_returns_null_for_unknown() => Assert.Null(Tailscale.ParseStatus(Sample).FindPeer("100.64.0.99"));

    [Fact]
    public void ParseStatus_handles_stopped_and_garbage()
    {
        Assert.False(Tailscale.ParseStatus("""{ "BackendState": "Stopped" }""").Connected);
        Assert.Equal("NotRunning", Tailscale.ParseStatus("failed to connect to local tailscaled").BackendState);
        Assert.Equal("Error", Tailscale.ParseStatus("{ not json").BackendState);
    }
}
