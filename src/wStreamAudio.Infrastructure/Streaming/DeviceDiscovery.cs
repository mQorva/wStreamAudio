using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Core.Settings;

namespace wStreamAudio.Infrastructure.Streaming;

/// <summary>Sucht Geräte und übernimmt sie in die Einstellungen. Vom UI-Thread aufrufen, die Übernahme läuft dort weiter.</summary>
public sealed class DeviceDiscovery(ILmsClient lms, IDlnaService dlna, IAirPlayDiscovery airPlay, ISettingsService settings)
{
    private Dictionary<string, PlayerSnapshot> _players = [];

    /// <summary>Letzter vom LMS gemeldeter Zustand; null, wenn der Player dort nicht bekannt ist.</summary>
    public PlayerSnapshot? PlayerState(string id) => _players.GetValueOrDefault(id);

    public event EventHandler<DeviceKind>? Refreshed;

    /// <returns>Anzahl der gefundenen Geräte.</returns>
    public async Task<int> RefreshAsync(DeviceKind kind)
    {
        var model = settings.Current;
        int count;
        switch (kind)
        {
            case DeviceKind.Lms:
                IReadOnlyList<PlayerSnapshot> players;
                try { players = await lms.GetPlayersAsync(); }
                catch
                {
                    _players = [];
                    Refreshed?.Invoke(this, kind);
                    throw;
                }
                _players = players.ToDictionary(p => p.Id);
                DeviceMerge.Players(model, players);
                count = model.Players.Count(p => !p.IsLocalDevice && _players.ContainsKey(p.Id));
                break;
            case DeviceKind.Dlna:
                var renderers = await dlna.DiscoverRenderersAsync(TimeSpan.FromSeconds(4));
                // Tatsächliche Lautstärke übernehmen, damit der Regler beim Anfassen nicht springt.
                var volumes = await Task.WhenAll(renderers.Select(r => dlna.GetVolumeAsync(r)));
                DeviceMerge.Dlna(model, renderers);
                foreach (var (renderer, volume) in renderers.Zip(volumes))
                {
                    if (volume is { } v && model.FindDevice(new(DeviceKind.Dlna, renderer.Udn)) is { } entry) entry.Volume = v;
                }
                count = renderers.Count;
                break;
            default:
                var receivers = await airPlay.DiscoverAsync();
                DeviceMerge.AirPlay(model, receivers);
                count = receivers.Count;
                break;
        }
        settings.NotifyChanged();
        Refreshed?.Invoke(this, kind);
        return count;
    }
}
