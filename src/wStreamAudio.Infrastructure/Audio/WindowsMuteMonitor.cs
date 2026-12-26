using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using wStreamAudio.Core.Abstractions;

namespace wStreamAudio.Infrastructure.Audio;

/// <summary>Beobachtet die Stummschaltung des Windows-Standardgeräts, auch nach einem Gerätewechsel.</summary>
public sealed class WindowsMuteMonitor : ISystemMute, IDisposable
{
    private readonly IAudioEndpointCatalog _endpoints;
    private readonly ILogger<WindowsMuteMonitor> _log;
    private readonly object _lock = new();
    private MMDevice? _device;
    private AudioEndpointVolume? _volume;
    private bool _disposed;

    public WindowsMuteMonitor(IAudioEndpointCatalog endpoints, ILogger<WindowsMuteMonitor> log)
    {
        _endpoints = endpoints;
        _log = log;
        _endpoints.EndpointsChanged += OnEndpointsChanged;
        // COM-Objekte im MTA anlegen; der UI-Thread ist ein STA und dürfte sie nicht mit den Callback-Threads teilen.
        Task.Run(Bind).Wait();
    }

    public bool IsMuted { get; private set; }
    public event EventHandler? Changed;

    private void OnEndpointsChanged(object? sender, EventArgs e) => Task.Run(Bind);

    private void Bind()
    {
        lock (_lock)
        {
            Release();
            if (_disposed) return;
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                _device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                _volume = _device.AudioEndpointVolume;
                _volume.OnVolumeNotification += OnVolumeNotification;
                Update(_volume.Mute);
            }
            catch (Exception ex) { _log.LogWarning(ex, "Stummschaltung nicht ermittelbar"); }
        }
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data) => Update(data.Muted);

    private void Update(bool muted)
    {
        if (IsMuted == muted) return;
        IsMuted = muted;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Release()
    {
        try
        {
            if (_volume is not null) _volume.OnVolumeNotification -= OnVolumeNotification;
            _device?.Dispose();
        }
        catch { /* Gerät kann schon entfernt sein. */ }
        _volume = null;
        _device = null;
    }

    public void Dispose()
    {
        _endpoints.EndpointsChanged -= OnEndpointsChanged;
        Task.Run(() => { lock (_lock) { _disposed = true; Release(); } }).Wait(TimeSpan.FromSeconds(2));
    }
}
