using System.ComponentModel;
using wStreamAudio.Core.Models;
using wStreamAudio.Infrastructure.Streaming;
using wStreamAudio.Localization;

namespace wStreamAudio.ViewModels;

/// <summary>
/// Ein Gerät in der Oberfläche. Alle Werte kommen direkt aus den Einstellungen, Änderungen gehen an die Pipeline.
/// Dadurch zeigen Mini-Fenster und Streaming-Seite immer denselben Stand.
/// </summary>
public sealed class DeviceItem(IDeviceEntry entry, StreamPipelineCoordinator pipeline, DeviceDiscovery discovery) : INotifyPropertyChanged
{
    public IDeviceEntry Entry { get; } = entry;
    public string DisplayName => Entry.DisplayName;

    public bool IsEnabled
    {
        get => Entry.IsEnabled;
        set { if (value != Entry.IsEnabled) _ = pipeline.SetEnabledAsync(Entry.Key, value); }
    }

    public bool IsActive
    {
        get => Entry.IsActive;
        set { if (value != Entry.IsActive) _ = pipeline.SetActiveAsync(Entry.Key, value); }
    }

    public double Volume
    {
        get => Entry.Volume;
        set { if ((int)value != Entry.Volume) _ = pipeline.SetVolumeAsync(Entry.Key, (int)value); }
    }

    public string VolumeText => Entry.Volume.ToString();

    // Segoe Fluent Icons: Warnung, Lautsprecher, Lautsprecher stumm
    public string Glyph => pipeline.FailureOf(Entry.Key) is not null ? "\uE7BA" : IsActive ? "\uE767" : "\uE74F";
    public double Opacity => IsEnabled ? 1 : 0.55;

    public string StatusText
    {
        get
        {
            if (pipeline.FailureOf(Entry.Key) is { } failure)
                return failure.Detail is { } detail ? Strings.DevFailed(detail) : Strings.DevOffline;
            return Entry switch
            {
                PersistedPlayer p => discovery.PlayerState(p.Id) switch
                {
                    { IsPlaying: true } => Strings.DevPlaying,
                    { IsConnected: true } => Strings.DevOnline,
                    _ => Strings.DevOffline
                },
                Core.Settings.PersistedDlnaRenderer d => d.ModelName ?? d.Manufacturer ?? "DLNA",
                Core.Settings.PersistedAirPlayDevice a => string.IsNullOrEmpty(a.Model) ? a.Host : $"{a.Model} · {a.Host}",
                _ => string.Empty
            };
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>Liest alle Werte neu ein. Auf dem UI-Thread aufrufen.</summary>
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
