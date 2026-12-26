using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using wStreamAudio.Core.Abstractions;

namespace wStreamAudio.Infrastructure.Audio;

public sealed class WindowsAudioEndpointCatalog : IAudioEndpointCatalog, IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator _notifications = new();

    public WindowsAudioEndpointCatalog() => _notifications.RegisterEndpointNotificationCallback(this);

    public event EventHandler? EndpointsChanged;

    public IReadOnlyList<AudioEndpointInfo> EnumerateRenderEndpoints()
    {
        var defaultId = GetDefaultRenderEndpoint()?.Id;
        using var enumerator = new MMDeviceEnumerator();
        var list = new List<AudioEndpointInfo>();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            list.Add(new AudioEndpointInfo(device.ID, device.FriendlyName, device.ID == defaultId));
            device.Dispose();
        }
        return list;
    }

    public AudioEndpointInfo? GetDefaultRenderEndpoint()
    {
        using var enumerator = new MMDeviceEnumerator();
        try
        {
            using var d = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return new AudioEndpointInfo(d.ID, d.FriendlyName, true);
        }
        catch
        {
            return null;
        }
    }

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia) EndpointsChanged?.Invoke(this, EventArgs.Empty);
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) => EndpointsChanged?.Invoke(this, EventArgs.Empty);
    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) { }
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) { }
    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        try { _notifications.UnregisterEndpointNotificationCallback(this); } catch { /* beim Beenden unkritisch */ }
        _notifications.Dispose();
    }
}
