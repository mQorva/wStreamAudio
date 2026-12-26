using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Core.Settings;

namespace wStreamAudio.Infrastructure.Streaming;

/// <summary>Warum ein Gerät nicht mitspielt. <see cref="Detail"/> ist leer, wenn der LMS den Player als offline meldet.</summary>
public sealed record DeviceFailure(string? Detail);

/// <summary>
/// Einzige Stelle, die Aufnahme, Stream-Server und Wiedergabegeräte steuert. Oberflächen ändern Geräte nur
/// über die Methoden hier: Sie speichern den Wunschzustand, und <see cref="ReconcileAsync"/> gleicht
/// die laufende Wiedergabe daran an.
/// </summary>
public sealed class StreamPipelineCoordinator : IAsyncDisposable
{
    private readonly IAudioCapture _capture;
    private readonly IAudioEndpointCatalog _endpoints;
    private readonly IStreamServer _server;
    private readonly ILmsClient _lms;
    private readonly ISystemMute _mute;
    private readonly IDlnaService _dlna;
    private readonly IAirPlaySender _airPlay;
    private readonly ISettingsService _settings;
    private readonly IFirewallService _firewall;
    private readonly ILogger<StreamPipelineCoordinator> _log;

    // Serialisiert Start, Stopp und Geräteänderungen.
    private readonly SemaphoreSlim _gate = new(1, 1);
    /// <summary>Geräte, die gerade durch uns spielen, mit der Aktion zum Abschalten.</summary>
    private readonly ConcurrentDictionary<DeviceKey, Func<CancellationToken, Task>> _playing = new();
    private readonly ConcurrentDictionary<DeviceKey, DeviceFailure> _failures = new();
    private readonly Dictionary<DeviceKey, int> _pendingVolumes = [];
    private readonly HashSet<DeviceKey> _sendingVolume = [];
    private int _firewallPort;
    private int _sourceCheck;

    public StreamPipelineCoordinator(
        IAudioCapture capture, IAudioEndpointCatalog endpoints, IStreamServer server, ILmsClient lms, ISystemMute mute,
        IDlnaService dlna, IAirPlaySender airPlay, ISettingsService settings, IFirewallService firewall,
        ILogger<StreamPipelineCoordinator> log)
    {
        _capture = capture;
        _endpoints = endpoints;
        _server = server;
        _lms = lms;
        _mute = mute;
        _dlna = dlna;
        _airPlay = airPlay;
        _settings = settings;
        _firewall = firewall;
        _log = log;

        _capture.Frame += OnAudioFrame;
        _capture.Interrupted += OnSourceMayHaveChanged;
        _endpoints.EndpointsChanged += OnSourceMayHaveChanged;
        _mute.Changed += OnMuteChanged;
    }

    public bool IsStreaming { get; private set; }
    public Uri? StreamUrl => _server.StreamUrl;

    /// <summary>Grund, warum die laufende Wiedergabe gerade keinen Ton aufnehmen kann.</summary>
    public string? SourceError { get; private set; }

    public event EventHandler<bool>? StreamingChanged;
    /// <summary>Auswahl, Lautstärke oder Fehlerzustand eines Geräts hat sich geändert.</summary>
    public event EventHandler<DeviceKey>? DeviceChanged;
    public event EventHandler? SourceChanged;

    public DeviceFailure? FailureOf(DeviceKey key) => _failures.GetValueOrDefault(key);
    public bool HasFailures => !_failures.IsEmpty;

    public async Task StartAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (IsStreaming) return;
            var port = _settings.Current.Streaming.HttpPort;

            if (_settings.Current.Streaming.SetFirewallRule && _firewallPort != port)
            {
                // Je Port nur einmal pro Sitzung, damit eine abgelehnte Windows-Abfrage nicht ständig wiederkommt.
                _firewallPort = port;
                try { await _firewall.EnsureInboundRuleAsync("wStreamAudio", port, ct).ConfigureAwait(false); }
                catch (Exception ex) { _log.LogWarning(ex, "Firewall-Regel konnte nicht gesetzt werden"); }
            }

            try
            {
                await _server.StartAsync(port, ct).ConfigureAwait(false);
                await StartCaptureAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                await _capture.StopAsync(CancellationToken.None).ConfigureAwait(false);
                await _server.StopAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }

            foreach (var key in _failures.Keys) SetFailure(key, null);
            await ReconcileAsync(ct).ConfigureAwait(false);
            IsStreaming = true;
        }
        finally { _gate.Release(); }
        StreamingChanged?.Invoke(this, true);
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!IsStreaming) return;
            await Task.WhenAll(_playing.Keys.Select(k => DetachAsync(k, ct))).ConfigureAwait(false);
            await _capture.StopAsync(ct).ConfigureAwait(false);
            await _server.StopAsync(ct).ConfigureAwait(false);
            SourceError = null;
            IsStreaming = false;
        }
        finally { _gate.Release(); }
        StreamingChanged?.Invoke(this, false);
    }

    // ===== Geräte =====

    public Task SetActiveAsync(DeviceKey key, bool active) => ChangeAsync(key, d => d.IsActive = active);

    /// <summary>Ein ausgeblendetes Gerät spielt auch nicht mehr mit.</summary>
    public Task SetEnabledAsync(DeviceKey key, bool enabled) => ChangeAsync(key, d =>
    {
        d.IsEnabled = enabled;
        if (!enabled) d.IsActive = false;
    });

    public Task RemoveAsync(DeviceKey key)
    {
        _settings.Current.RemoveDevice(key);
        _settings.NotifyChanged();
        return ApplyDevicesAsync();
    }

    private Task ChangeAsync(DeviceKey key, Action<IDeviceEntry> change)
    {
        if (_settings.Current.FindDevice(key) is not { } entry) return Task.CompletedTask;
        change(entry);
        _settings.NotifyChanged();
        SetFailure(key, null);
        DeviceChanged?.Invoke(this, key);
        return ApplyDevicesAsync();
    }

    /// <summary>Gleicht die laufende Wiedergabe an die Einstellungen an, z.B. nach dem Abschalten eines Dienstes.</summary>
    public async Task ApplyDevicesAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { if (IsStreaming) await ReconcileAsync(CancellationToken.None).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    /// <summary>Speichert die Lautstärke und sendet sie. Beim Ziehen am Regler geht nur der jeweils neueste Wert raus.</summary>
    public async Task SetVolumeAsync(DeviceKey key, int percent)
    {
        if (_settings.Current.FindDevice(key) is not { } entry) return;
        entry.Volume = Math.Clamp(percent, 0, 100);
        _settings.NotifyChanged();
        DeviceChanged?.Invoke(this, key);

        lock (_pendingVolumes)
        {
            _pendingVolumes[key] = entry.Volume;
            if (!_sendingVolume.Add(key)) return;
        }
        while (true)
        {
            int volume;
            lock (_pendingVolumes)
            {
                if (!_pendingVolumes.Remove(key, out volume)) { _sendingVolume.Remove(key); return; }
            }
            try { await SendVolumeAsync(entry, volume, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) { _log.LogDebug(ex, "Lautstärke für {Key} nicht übertragen", key); }
        }
    }

    private Task SendVolumeAsync(IDeviceEntry entry, int volume, CancellationToken ct) => entry switch
    {
        PersistedPlayer p => _lms.SetVolumeAsync(p.Id, _mute.IsMuted ? 0 : volume, ct),
        PersistedDlnaRenderer d when ToRenderer(d) is { } r => _dlna.SetVolumeAsync(r, volume, ct),
        PersistedAirPlayDevice a => _airPlay.SetVolumeAsync(ToAirPlay(a), volume, ct),
        _ => Task.CompletedTask
    };

    private IEnumerable<IDeviceEntry> WantedDevices()
    {
        var s = _settings.Current;
        return Enum.GetValues<DeviceKind>().Where(s.Services.IsOn).SelectMany(s.Devices).Where(d => d.IsEnabled && d.IsActive);
    }

    /// <summary>Nur unter <see cref="_gate"/> aufrufen. Bereits gescheiterte Geräte bleiben bis zur nächsten Auswahl außen vor.</summary>
    private async Task ReconcileAsync(CancellationToken ct)
    {
        var wanted = WantedDevices().ToList();
        await Task.WhenAll(_playing.Keys.Except(wanted.Select(d => d.Key)).Select(k => DetachAsync(k, ct, leaveGroup: true)))
            .ConfigureAwait(false);

        var missing = wanted.Where(d => !_playing.ContainsKey(d.Key) && !_failures.ContainsKey(d.Key)).ToList();
        if (missing.Count == 0) return;
        var url = _server.StreamUrl?.ToString() ?? throw new InvalidOperationException("Stream-Server läuft nicht.");

        var tasks = missing.Where(d => d is not PersistedPlayer).Select(d => AttachDirectAsync(d, url, ct)).ToList();
        var players = missing.OfType<PersistedPlayer>().ToList();
        if (players.Count > 0) tasks.Add(AttachPlayersAsync(players, url, ct));
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task AttachPlayersAsync(List<PersistedPlayer> players, string url, CancellationToken ct)
    {
        HashSet<string> online;
        try { online = (await _lms.GetPlayersAsync(ct).ConfigureAwait(false)).Where(p => p.IsConnected).Select(p => p.Id).ToHashSet(); }
        catch (Exception ex)
        {
            foreach (var p in players) Fail(p, ex);
            return;
        }

        var master = _playing.Keys.FirstOrDefault(k => k.Kind == DeviceKind.Lms).Id;
        var groupIsPlaying = master is not null;
        foreach (var p in players)
        {
            if (!online.Contains(p.Id)) { Fail(p, null); continue; }
            try
            {
                await SendVolumeAsync(p, p.TrimPercent, ct).ConfigureAwait(false);
                await _lms.PowerOnAsync(p.Id, ct).ConfigureAwait(false);
                if (master is null) master = p.Id;
                else await _lms.SyncAsync(master, p.Id, ct).ConfigureAwait(false);
                Playing(p, c => _lms.StopAsync(p.Id, c));
            }
            catch (Exception ex) { Fail(p, ex); }
        }
        if (master is null || groupIsPlaying) return;

        // Erst die Gruppe bilden, dann einmal starten: So beginnen alle Player gleichzeitig.
        try { await _lms.PlayUrlAsync(master, url, ct).ConfigureAwait(false); }
        catch (Exception ex)
        {
            foreach (var p in players.Where(p => _playing.TryRemove(((IDeviceEntry)p).Key, out _))) Fail(p, ex);
        }
    }

    private async Task AttachDirectAsync(IDeviceEntry entry, string url, CancellationToken ct)
    {
        try
        {
            if (entry is PersistedDlnaRenderer d)
            {
                var renderer = ToRenderer(d) ?? throw new InvalidOperationException("Ungültige Geräteadresse.");
                await _dlna.PlayUrlAsync(renderer, url, prebufferMs: _settings.Current.Services.DlnaBufferMs, ct: ct).ConfigureAwait(false);
                Playing(entry, c => _dlna.StopAsync(renderer, c));
            }
            else if (entry is PersistedAirPlayDevice a)
            {
                var device = ToAirPlay(a);
                await _airPlay.PlayAsync(device, a.VolumePercent, ct).ConfigureAwait(false);
                Playing(entry, c => _airPlay.StopAsync(device, c));
            }
        }
        catch (Exception ex) { Fail(entry, ex); }
    }

    private void Playing(IDeviceEntry entry, Func<CancellationToken, Task> stop) => _playing[entry.Key] = stop;

    private async Task DetachAsync(DeviceKey key, CancellationToken ct, bool leaveGroup = false)
    {
        if (!_playing.TryRemove(key, out var stop)) return;
        try
        {
            // Ein Stopp gilt im LMS für die ganze Gruppe. Ein einzelner Player muss sie deshalb zuerst verlassen.
            if (leaveGroup && key.Kind == DeviceKind.Lms) await _lms.UnsyncAsync(key.Id, ct).ConfigureAwait(false);
            await stop(ct).ConfigureAwait(false);
        }
        catch (Exception ex) { _log.LogDebug(ex, "Stopp für {Key} fehlgeschlagen", key); }
    }

    private void Fail(IDeviceEntry entry, Exception? ex)
    {
        _log.LogWarning(ex, "Wiedergabe auf {Name} fehlgeschlagen", entry.DisplayName);
        StreamLog.Write($"device {entry.Key} failed: {ex?.Message ?? "offline"}");
        SetFailure(entry.Key, new DeviceFailure(ex?.Message));
    }

    private void SetFailure(DeviceKey key, DeviceFailure? failure)
    {
        if (failure is null) { if (!_failures.TryRemove(key, out _)) return; }
        else _failures[key] = failure;
        DeviceChanged?.Invoke(this, key);
    }

    private static DlnaRenderer? ToRenderer(PersistedDlnaRenderer p)
    {
        if (!Uri.TryCreate(p.AvTransportControlUrl, UriKind.Absolute, out var avTransport)) return null;
        Uri.TryCreate(p.RenderingControlUrl, UriKind.Absolute, out var rendering);
        return new DlnaRenderer
        {
            Udn = p.Udn, FriendlyName = p.FriendlyName, AvTransportControlUrl = avTransport, RenderingControlUrl = rendering,
            Manufacturer = p.Manufacturer, ModelName = p.ModelName
        };
    }

    private static AirPlayDevice ToAirPlay(PersistedAirPlayDevice p) => new()
    {
        Id = p.Id, FriendlyName = p.FriendlyName, Host = p.Host, Port = p.Port, EncryptionTypes = p.EncryptionTypes, Model = p.Model
    };

    private void OnMuteChanged(object? sender, EventArgs e)
    {
        if (!IsStreaming) return;
        foreach (var key in _playing.Keys.Where(k => k.Kind == DeviceKind.Lms))
        {
            if (_settings.Current.FindDevice(key) is { } entry) _ = SetVolumeAsync(key, entry.Volume);
        }
    }

    // ===== Audio-Quelle =====

    /// <summary>Wählt die Audio-Quelle und schaltet einen laufenden Stream sofort um.</summary>
    public Task SelectSourceAsync(string profileId)
    {
        _settings.Current.ActiveCaptureProfileId = profileId;
        _settings.NotifyChanged();
        SourceChanged?.Invoke(this, EventArgs.Empty);
        return ApplySourceAsync();
    }

    /// <summary>Nimmt bei laufendem Stream das Gerät auf, das die gewählte Quelle jetzt vorgibt.</summary>
    public async Task ApplySourceAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsStreaming || (SourceError is null && _capture.EndpointId is { } current && current == WantedEndpointId())) return;
            try
            {
                await StartCaptureAsync(CancellationToken.None).ConfigureAwait(false);
                SourceError = null;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Audio-Quelle nicht verfügbar");
                SourceError = ex.Message;
            }
        }
        finally { _gate.Release(); }
        SourceChanged?.Invoke(this, EventArgs.Empty);
    }

    private string? WantedEndpointId()
    {
        var profile = _settings.Current.ActiveCaptureProfile();
        return profile.FollowDefaultEndpoint ? _endpoints.GetDefaultRenderEndpoint()?.Id : profile.EndpointId;
    }

    private async Task StartCaptureAsync(CancellationToken ct)
    {
        await _capture.StartAsync(_settings.Current.ActiveCaptureProfile(), ct).ConfigureAwait(false);
        // Format sofort weiterreichen: Bei Stille liefert Windows sonst keinen Block, aus dem der Server es ableiten könnte.
        _server.SetFormat(_capture.SampleRate, _capture.Channels);
        StreamLog.Write($"capture {_capture.SampleRate}Hz/{_capture.Channels}ch on {_capture.EndpointId}");
    }

    private void OnSourceMayHaveChanged(object? sender, EventArgs e)
    {
        if (!IsStreaming) return;
        // Windows meldet einen Gerätewechsel mehrfach. Erst reagieren, wenn kurz Ruhe ist.
        var check = Interlocked.Increment(ref _sourceCheck);
        _ = Task.Run(async () =>
        {
            await Task.Delay(300).ConfigureAwait(false);
            if (check != Volatile.Read(ref _sourceCheck)) return;
            try { await ApplySourceAsync().ConfigureAwait(false); }
            catch (Exception ex) { _log.LogWarning(ex, "Audio-Quelle konnte nicht geprüft werden"); }
        });
    }

    private void OnAudioFrame(object? sender, AudioFrameEventArgs e)
    {
        var span = e.Buffer.AsSpan(0, e.Length);
        _server.PushPcmFrame(span, _capture.SampleRate, _capture.Channels);
        _airPlay.PushPcmFrame(span, _capture.SampleRate);
    }

    public async ValueTask DisposeAsync()
    {
        _capture.Interrupted -= OnSourceMayHaveChanged;
        _endpoints.EndpointsChanged -= OnSourceMayHaveChanged;
        _mute.Changed -= OnMuteChanged;
        try { await StopAsync().ConfigureAwait(false); } catch { /* Beenden darf nicht scheitern. */ }
        _capture.Frame -= OnAudioFrame;
    }
}
