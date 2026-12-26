using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Core.Settings;
using wStreamAudio.Infrastructure.Streaming;
using Xunit;

namespace wStreamAudio.Infrastructure.Tests;

public sealed class StreamPipelineCoordinatorTests
{
    private readonly Fakes _f = new();
    private readonly StreamPipelineCoordinator _sut;

    public StreamPipelineCoordinatorTests() =>
        _sut = new(_f, _f, _f, _f, _f, _f, _f, _f, _f, NullLogger<StreamPipelineCoordinator>.Instance);

    private static DeviceKey Lms(string id) => new(DeviceKind.Lms, id);
    private static readonly DeviceKey Tv = new(DeviceKind.Dlna, "tv");
    private static readonly DeviceKey Kino = new(DeviceKind.AirPlay, "kino");

    private void AddPlayers(params string[] ids)
    {
        foreach (var id in ids) _f.Current.Players.Add(new() { Id = id, InActiveSyncGroup = true });
    }

    private void AddTv(bool active = true) => _f.Current.DlnaRenderers.Add(new()
    {
        Udn = "tv", FriendlyName = "TV", AvTransportControlUrl = "http://tv/av", RenderingControlUrl = "http://tv/rc", IsPlayActive = active
    });

    private void AddKino(bool active = true) => _f.Current.AirPlayDevices.Add(new()
    {
        Id = "kino", FriendlyName = "Kino", Host = "kino", IsPlayActive = active, VolumePercent = 30
    });

    private string[] Calls(string prefix) => _f.Log.Where(c => c.StartsWith(prefix)).ToArray();

    [Fact]
    public async Task Start_builds_the_group_before_playing_once()
    {
        AddPlayers("a", "b", "c");
        await _sut.StartAsync();
        Assert.Equal(["lms sync a+b", "lms sync a+c", "lms play a"], _f.Log.Where(c => c.StartsWith("lms sync") || c.StartsWith("lms play")));
    }

    [Fact]
    public async Task Offline_player_never_becomes_the_group_leader()
    {
        AddPlayers("a", "b");
        _f.Offline.Add("a");
        await _sut.StartAsync();
        Assert.Equal(["lms play b"], Calls("lms play"));
        Assert.Equal(new DeviceFailure(null), _sut.FailureOf(Lms("a")));
    }

    [Fact]
    public async Task Switching_one_player_off_leaves_the_group_first()
    {
        AddPlayers("a", "b");
        await _sut.StartAsync();
        _f.Log.Clear();
        await _sut.SetActiveAsync(Lms("a"), false);
        Assert.Equal(["lms unsync a", "lms stop a"], _f.Log);
        _f.Log.Clear();
        await _sut.SetActiveAsync(Lms("a"), true);
        Assert.Equal(["lms sync b+a"], Calls("lms sync"));
        Assert.Empty(Calls("lms play"));
    }

    [Fact]
    public async Task Devices_join_and_leave_a_running_stream()
    {
        AddTv(active: false);
        AddKino(active: false);
        await _sut.StartAsync();
        await _sut.SetActiveAsync(Tv, true);
        await _sut.SetActiveAsync(Kino, true);
        await _sut.SetVolumeAsync(Tv, 12);
        await _sut.SetVolumeAsync(Kino, 13);
        await _sut.SetEnabledAsync(Tv, false);
        await _sut.RemoveAsync(Kino);
        Assert.Equal(["dlna play tv", "airplay play kino 30", "dlna volume tv 12", "airplay volume kino 13", "dlna stop tv", "airplay stop kino"], _f.Log);
        Assert.False(_f.Current.DlnaRenderers[0].IsPlayActive);
    }

    [Fact]
    public async Task Disabled_service_stays_silent_and_stops_when_switched_off()
    {
        AddTv();
        AddKino();
        _f.Current.Services.AirPlay = false;
        await _sut.StartAsync();
        Assert.Equal(["dlna play tv"], _f.Log);
        _f.Current.Services.Dlna = false;
        await _sut.ApplyDevicesAsync();
        Assert.Equal(["dlna play tv", "dlna stop tv"], _f.Log);
    }

    [Fact]
    public async Task Stop_leaves_devices_alone_that_the_stream_never_used()
    {
        AddTv(active: false);
        AddKino();
        await _sut.StartAsync();
        await _sut.StopAsync();
        Assert.Equal(["airplay play kino 30", "airplay stop kino"], _f.Log);
    }

    [Fact]
    public async Task Failed_device_is_reported_and_retried_only_on_request()
    {
        AddTv();
        AddKino();
        _f.FailDlna = true;
        await _sut.StartAsync();
        Assert.True(_sut.IsStreaming);
        Assert.NotNull(_sut.FailureOf(Tv)?.Detail);
        _f.FailDlna = false;
        await _sut.ApplyDevicesAsync();
        Assert.Empty(Calls("dlna play"));
        await _sut.SetActiveAsync(Tv, true);
        Assert.Single(Calls("dlna play"));
        Assert.False(_sut.HasFailures);
    }

    [Fact]
    public async Task Failed_start_releases_the_server_and_can_be_repeated()
    {
        _f.DefaultEndpoint = null;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.StartAsync());
        Assert.False(_sut.IsStreaming);
        Assert.False(_f.ServerRunning);
        _f.DefaultEndpoint = "ep1";
        await _sut.StartAsync();
        Assert.True(_f.ServerRunning);
    }

    [Fact]
    public async Task Running_stream_follows_the_selected_source_and_the_default_device()
    {
        _f.Current.CaptureProfiles.Add(new() { Id = "default" });
        _f.Current.CaptureProfiles.Add(new() { Id = "fixed", FollowDefaultEndpoint = false, EndpointId = "spdif" });
        await _sut.StartAsync();
        await _sut.SelectSourceAsync("fixed");
        Assert.Equal("spdif", _f.EndpointId);
        await _sut.SelectSourceAsync("default");
        _f.DefaultEndpoint = "ep2";
        _f.RaiseEndpointsChanged();
        await Until(() => _f.EndpointId == "ep2");
        _f.DefaultEndpoint = null;
        _f.RaiseEndpointsChanged();
        await Until(() => _sut.SourceError is not null);
        _f.DefaultEndpoint = "ep1";
        _f.RaiseEndpointsChanged();
        await Until(() => _sut.SourceError is null && _f.EndpointId == "ep1");
    }

    [Fact]
    public async Task Each_port_is_checked_against_the_firewall()
    {
        await _sut.StartAsync();
        await _sut.StopAsync();
        await _sut.StartAsync();
        await _sut.StopAsync();
        _f.Current.Streaming.HttpPort = 9999;
        await _sut.StartAsync();
        Assert.Equal([8721, 9999], _f.FirewallPorts);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition());
    }

    private sealed class Fakes : IAudioCapture, IAudioEndpointCatalog, IStreamServer, ILmsClient, ISystemMute, IDlnaService,
        IAirPlaySender, ISettingsService, IFirewallService
    {
        public ConcurrentQueue<string> Log { get; } = new();
        public HashSet<string> Offline { get; } = [];
        public List<int> FirewallPorts { get; } = [];
        public string? DefaultEndpoint { get; set; } = "ep1";
        public bool FailDlna { get; set; }
        public bool ServerRunning { get; private set; }
        public void RaiseEndpointsChanged() => EndpointsChanged?.Invoke(this, EventArgs.Empty);
        private Task Call(string text) { Log.Enqueue(text); return Task.CompletedTask; }

        public SettingsModel Current { get; } = new();
        public Task<SettingsModel> LoadAsync(CancellationToken ct) => Task.FromResult(Current);
        public Task SaveAsync(CancellationToken ct) => Task.CompletedTask;
        public void NotifyChanged() { }

        public int SampleRate => 48000;
        public int Channels => 2;
        public string? EndpointId { get; private set; }
        Task IAudioCapture.StartAsync(CaptureProfile profile, CancellationToken ct)
        {
            EndpointId = null;
            EndpointId = (profile.FollowDefaultEndpoint ? DefaultEndpoint : profile.EndpointId) ?? throw new InvalidOperationException("kein Gerät");
            return Task.CompletedTask;
        }
        Task IAudioCapture.StopAsync(CancellationToken ct) { EndpointId = null; return Task.CompletedTask; }

        public IReadOnlyList<AudioEndpointInfo> EnumerateRenderEndpoints() => [];
        public AudioEndpointInfo? GetDefaultRenderEndpoint() => DefaultEndpoint is { } id ? new(id, id, true) : null;

        public bool IsRunning => ServerRunning;
        public Uri? StreamUrl => ServerRunning ? new("http://pc/stream.mp3") : null;
        public int Port => 0;
        Task IStreamServer.StartAsync(int port, CancellationToken ct) { ServerRunning = true; return Task.CompletedTask; }
        Task IStreamServer.StopAsync(CancellationToken ct) { ServerRunning = false; return Task.CompletedTask; }
        public void SetFormat(int sampleRate, int channels) { }
        void IStreamServer.PushPcmFrame(ReadOnlySpan<byte> pcm, int sampleRate, int channels) { }

        public Task<LmsConnectionTestResult> TestConnectionAsync(string host, int port, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PlayerSnapshot>> GetPlayersAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PlayerSnapshot>>(
            Current.Players.Select(p => new PlayerSnapshot { Id = p.Id, Name = p.Id, IsConnected = !Offline.Contains(p.Id) }).ToList());
        public Task PowerOnAsync(string id, CancellationToken ct) => Call($"lms power {id}");
        Task ILmsClient.SetVolumeAsync(string id, int volume, CancellationToken ct) => Call($"lms volume {id} {volume}");
        public Task SyncAsync(string master, string id, CancellationToken ct) => Call($"lms sync {master}+{id}");
        public Task UnsyncAsync(string id, CancellationToken ct) => Call($"lms unsync {id}");
        public Task PlayUrlAsync(string id, string url, CancellationToken ct) => Call($"lms play {id}");
        Task ILmsClient.StopAsync(string id, CancellationToken ct) => Call($"lms stop {id}");

        public bool IsMuted => false;

        public Task<IReadOnlyList<DlnaRenderer>> DiscoverRenderersAsync(TimeSpan timeout, CancellationToken ct) => throw new NotSupportedException();
        public Task PlayUrlAsync(DlnaRenderer r, string url, string mime, string title, int buffer, CancellationToken ct)
            => FailDlna ? throw new HttpRequestException("aus") : Call($"dlna play {r.Udn}");
        public Task StopAsync(DlnaRenderer r, CancellationToken ct) => Call($"dlna stop {r.Udn}");
        public Task SetVolumeAsync(DlnaRenderer r, int percent, CancellationToken ct) => Call($"dlna volume {r.Udn} {percent}");
        public Task<int?> GetVolumeAsync(DlnaRenderer r, CancellationToken ct) => throw new NotSupportedException();

        public Task PlayAsync(AirPlayDevice d, int volume, CancellationToken ct) => Call($"airplay play {d.Id} {volume}");
        public Task StopAsync(AirPlayDevice d, CancellationToken ct) => Call($"airplay stop {d.Id}");
        public Task SetVolumeAsync(AirPlayDevice d, int volume, CancellationToken ct) => Call($"airplay volume {d.Id} {volume}");
        void IAirPlaySender.PushPcmFrame(ReadOnlySpan<byte> pcm, int sampleRate) { }

        public Task EnsureInboundRuleAsync(string name, int port, CancellationToken ct) { FirewallPorts.Add(port); return Task.CompletedTask; }

        public event EventHandler? EndpointsChanged;
#pragma warning disable CS0067
        public event EventHandler<AudioFrameEventArgs>? Frame;
        public event EventHandler<AudioLevelEventArgs>? LevelChanged;
        public event EventHandler? Interrupted;
        public event EventHandler? Changed;
        public event EventHandler? Saved;
#pragma warning restore CS0067
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
