using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Core.Networking;

namespace wStreamAudio.Core.Settings;

/// <summary>Übernimmt gefundene Geräte in die Einstellungen, ohne Namen, Reihenfolge oder Auswahl zu verlieren.</summary>
public static class DeviceMerge
{
    public static void Players(SettingsModel settings, IEnumerable<PlayerSnapshot> found)
    {
        foreach (var live in found)
        {
            var entry = settings.Players.FirstOrDefault(p => p.Id == live.Id);
            if (entry is null)
            {
                entry = new PersistedPlayer { Id = live.Id };
                Register(settings, entry, settings.Players);
                settings.Players.Add(entry);
            }
            entry.LastSeenName = live.Name;
            entry.LastSeenUtc = DateTimeOffset.UtcNow;
            entry.IsLocalDevice = LocalNetwork.IsLocal(live.Ip);
        }
    }

    public static void Dlna(SettingsModel settings, IEnumerable<DlnaRenderer> found)
    {
        foreach (var live in found)
        {
            var entry = settings.DlnaRenderers.FirstOrDefault(d => d.Udn == live.Udn);
            if (entry is null)
            {
                entry = new PersistedDlnaRenderer
                {
                    Udn = live.Udn, FriendlyName = live.FriendlyName,
                    AvTransportControlUrl = live.AvTransportControlUrl.AbsoluteUri
                };
                Register(settings, entry, settings.DlnaRenderers);
                settings.DlnaRenderers.Add(entry);
            }
            entry.FriendlyName = live.FriendlyName;
            entry.AvTransportControlUrl = live.AvTransportControlUrl.AbsoluteUri;
            entry.RenderingControlUrl = live.RenderingControlUrl?.AbsoluteUri;
            entry.Manufacturer = live.Manufacturer;
            entry.ModelName = live.ModelName;
            entry.LastSeenUtc = DateTimeOffset.UtcNow;
        }
    }

    public static void AirPlay(SettingsModel settings, IEnumerable<AirPlayDevice> found)
    {
        foreach (var live in found)
        {
            if (LocalNetwork.IsLocal(live.Host)) continue;

            // Unter einer Adresse können mehrere Empfänger laufen, daher zählt zur Adresse immer auch der Name.
            // So findet auch ein Gerät, das unter einer anderen Kennung gespeichert wurde, zu seinem Eintrag zurück.
            var matches = settings.AirPlayDevices
                .Where(a => a.Id == live.Id || (a.Host == live.Host && a.FriendlyName == live.FriendlyName))
                .OrderByDescending(a => a.IsPlayActive).ThenByDescending(a => a.IsEnabled).ThenBy(a => a.SortOrder)
                .ToList();
            var entry = matches.FirstOrDefault();
            if (entry is null)
            {
                entry = new PersistedAirPlayDevice { Id = live.Id, FriendlyName = live.FriendlyName, Host = live.Host };
                Register(settings, entry, settings.AirPlayDevices);
                settings.AirPlayDevices.Add(entry);
            }
            foreach (var duplicate in matches.Skip(1))
            {
                entry.CustomName ??= duplicate.CustomName;
                settings.AirPlayDevices.Remove(duplicate);
            }
            entry.Id = live.Id;
            entry.FriendlyName = live.FriendlyName;
            entry.Host = live.Host;
            entry.Port = live.Port;
            entry.EncryptionTypes = live.EncryptionTypes;
            entry.Model = live.Model;
            entry.LastSeenUtc = DateTimeOffset.UtcNow;
        }
    }

    private static void Register(SettingsModel settings, IDeviceEntry entry, IEnumerable<IDeviceEntry> existing)
    {
        entry.SortOrder = existing.Select(d => d.SortOrder).DefaultIfEmpty(0).Max() + 1;
        entry.IsEnabled = settings.General.AutoActivateNewDevices;
    }
}
