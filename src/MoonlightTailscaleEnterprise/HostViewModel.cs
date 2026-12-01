using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MoonlightTailscaleEnterprise;

public enum HostState { Checking, Online, Awake, Offline, Waking }

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class PendingWake
{
    public required bool StreamWhenReady { get; init; }
    public required string App { get; init; }
    public DateTime Started { get; } = DateTime.Now;
}

public sealed class HostViewModel : Observable
{
    public HostViewModel(HostConfig config) { Config = config; }

    public HostConfig Config { get; private set; }
    public string Name => Config.Name;
    public string Address => Config.Address;

    public PendingWake? Pending { get; set; }

    private HostState _state = HostState.Checking;
    public HostState State { get => _state; private set { if (Set(ref _state, value)) RaiseAll(); } }

    private bool _sunshine;
    public bool SunshineUp => _sunshine;

    private PeerInfo? _peer;
    public PeerInfo? Peer => _peer;

    public void Replace(HostConfig config)
    {
        Config = config;
        Raise(nameof(Name)); Raise(nameof(Address)); RaiseAll();
    }

    public void Update(TailscaleStatus? ts, bool sunshineUp)
    {
        _sunshine = sunshineUp;
        _peer = ts?.FindPeer(Config.Address);
        HostState s;
        if (ts == null) s = HostState.Checking;
        else if (sunshineUp) s = HostState.Online;
        else if (Pending != null) s = HostState.Waking;
        else if (_peer?.Online == true) s = HostState.Awake;
        else s = HostState.Offline;
        Set(ref _state, s, nameof(State));
        RaiseAll();
    }

    public void Tick() { if (State == HostState.Waking) Raise(nameof(StatusText)); }

    private void RaiseAll()
    {
        Raise(nameof(StatusText)); Raise(nameof(Detail)); Raise(nameof(PrimaryText));
        Raise(nameof(PrimaryGlyph)); Raise(nameof(BadgeGlyph)); Raise(nameof(IsBusy));
    }

    public bool IsBusy => State == HostState.Waking;

    public string StatusText => State switch
    {
        HostState.Online => "Online · ready to stream",
        HostState.Awake => "On Tailscale · Sunshine not responding yet",
        HostState.Offline => "Offline",
        HostState.Waking => $"Waking… {(int)(DateTime.Now - (Pending?.Started ?? DateTime.Now)).TotalSeconds}s",
        _ => "Checking…",
    };

    public string Detail
    {
        get
        {
            if (State == HostState.Waking && Pending is { StreamWhenReady: true } p)
                return $"Will stream {p.App} as soon as it's ready";
            var conn = _peer == null ? "Not in your tailnet"
                : !string.IsNullOrEmpty(_peer.CurAddr) ? "Direct connection"
                : !string.IsNullOrEmpty(_peer.Relay) ? $"Relayed via {_peer.Relay.ToUpperInvariant()}"
                : "Tailscale";
            return $"{Config.Address}  ·  {conn}";
        }
    }

    public string PrimaryText => State switch
    {
        HostState.Online => $"Stream {Config.DefaultApp}",
        HostState.Waking => "Waking…",
        _ => "Wake & stream",
    };

    // Segoe Fluent Icons
    public string PrimaryGlyph => State == HostState.Online ? "" : "";

    public string BadgeGlyph => State switch
    {
        HostState.Online => "",   // check
        HostState.Awake => "",    // warning
        HostState.Waking => "",   // sync
        HostState.Offline => "",  // x
        _ => "",                  // unknown
    };
}
