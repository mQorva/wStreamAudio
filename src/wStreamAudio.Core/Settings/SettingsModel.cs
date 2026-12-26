using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using wStreamAudio.Core.Models;

namespace wStreamAudio.Core.Settings;

public enum AppTheme { System, Light, Dark }

public sealed class GeneralSettings : INotifyPropertyChanged
{
    private bool _autostart;
    private bool _launchMinimizedToTray;
    private bool _resumePlaybackOnStart;
    private bool _autoActivateNewDevices = true;
    private AppTheme _theme = AppTheme.System;
    private string _languageCode = "de";
    private Updates.UpdateInstallMode _updateMode = Updates.UpdateInstallMode.Start;
    private TimeSpan _updateTime = Updates.UpdateSchedule.DefaultTime;

    public bool Autostart { get => _autostart; set => Set(ref _autostart, value); }
    public bool LaunchMinimizedToTray { get => _launchMinimizedToTray; set => Set(ref _launchMinimizedToTray, value); }
    /// <summary>Wenn true und beim letzten Beenden lief der Stream: beim Start wieder anwerfen.</summary>
    public bool ResumePlaybackOnStart { get => _resumePlaybackOnStart; set => Set(ref _resumePlaybackOnStart, value); }
    /// <summary>Wenn true: neu entdeckte Player/Renderer/AirPlay-Empfänger landen mit IsEnabled=true
    /// in den Settings und tauchen sofort im Mini-Fenster auf. Wenn false: bleiben deaktiviert,
    /// der User muss sie auf der Streaming-Seite manuell aktivieren.</summary>
    public bool AutoActivateNewDevices { get => _autoActivateNewDevices; set => Set(ref _autoActivateNewDevices, value); }
    public AppTheme Theme { get => _theme; set => Set(ref _theme, value); }
    public string LanguageCode { get => _languageCode; set => Set(ref _languageCode, value); }
    /// <summary>Wann ein geladenes Update installiert wird. <see cref="UpdateTime"/> gilt nur bei fester Zeit.</summary>
    public Updates.UpdateInstallMode UpdateMode { get => _updateMode; set => Set(ref _updateMode, value); }
    public TimeSpan UpdateTime { get => _updateTime; set => Set(ref _updateTime, value); }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public sealed class LmsServerSettings : INotifyPropertyChanged
{
    private string _host = "lms.local";
    private int _port = Defaults.LmsHttpPort;

    public string Host { get => _host; set => Set(ref _host, value); }
    public int Port { get => _port; set => Set(ref _port, value); }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public sealed class StreamingSettings : INotifyPropertyChanged
{
    private int _httpPort = Defaults.StreamHttpPort;
    private bool _setFirewallRule = true;

    public int HttpPort { get => _httpPort; set => Set(ref _httpPort, value); }
    public bool SetFirewallRule { get => _setFirewallRule; set => Set(ref _setFirewallRule, value); }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>
/// Master-Schalter für die drei Ausgabe-Dienste. Wer z.B. nur DLNA nutzt, kann LMS hier aus
/// machen — dann verschwinden die zugehörigen Sektionen in der UI und die Pipeline spart sich
/// Discovery/Streaming-Versuche.
/// </summary>
public sealed class ServicesSettings : INotifyPropertyChanged
{
    private bool _squeezeBox = true;
    private bool _dlna = true;
    private bool _airPlay = true;
    private int _dlnaBufferMs = 3000;
    private bool _dlnaAutoDiscover = true;
    private bool _airPlayAutoDiscover = true;

    public bool SqueezeBox { get => _squeezeBox; set => Set(ref _squeezeBox, value); }
    public bool Dlna { get => _dlna; set => Set(ref _dlna, value); }
    public bool AirPlay { get => _airPlay; set => Set(ref _airPlay, value); }

    public bool IsOn(DeviceKind kind) => kind switch
    {
        DeviceKind.Lms => SqueezeBox,
        DeviceKind.Dlna => Dlna,
        _ => AirPlay,
    };

    /// <summary>Stille in ms, die ein DLNA-Renderer beim Verbinden vorab bekommt.</summary>
    public int DlnaBufferMs { get => _dlnaBufferMs; set => Set(ref _dlnaBufferMs, value); }

    /// <summary>Beim Öffnen der Streaming-Seite automatisch SSDP-Discovery anstoßen.</summary>
    public bool DlnaAutoDiscover { get => _dlnaAutoDiscover; set => Set(ref _dlnaAutoDiscover, value); }

    /// <summary>Beim Öffnen der Streaming-Seite automatisch mDNS-Discovery anstoßen.</summary>
    public bool AirPlayAutoDiscover { get => _airPlayAutoDiscover; set => Set(ref _airPlayAutoDiscover, value); }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public sealed class SettingsModel
{
    public GeneralSettings General { get; set; } = new();
    public LmsServerSettings Lms { get; set; } = new();
    public StreamingSettings Streaming { get; set; } = new();
    public ServicesSettings Services { get; set; } = new();

    public ObservableCollection<CaptureProfile> CaptureProfiles { get; set; } = new();
    public string? ActiveCaptureProfileId { get; set; }

    /// <summary>Persistierte Player-Settings, identifiziert per Id (MAC).</summary>
    public ObservableCollection<PersistedPlayer> Players { get; set; } = new();

    /// <summary>Persistierte direkt-angesteuerte DLNA-Renderer (ohne LMS-Sync).</summary>
    public ObservableCollection<PersistedDlnaRenderer> DlnaRenderers { get; set; } = new();

    /// <summary>Persistierte AirPlay-Empfänger (ohne LMS-Sync). Beim Start per mDNS aktualisiert.</summary>
    public ObservableCollection<PersistedAirPlayDevice> AirPlayDevices { get; set; } = new();

    public IEnumerable<IDeviceEntry> Devices(DeviceKind kind) => (kind switch
    {
        DeviceKind.Lms => Players.Where(p => !p.IsLocalDevice).Cast<IDeviceEntry>(),
        DeviceKind.Dlna => DlnaRenderers,
        _ => AirPlayDevices,
    }).OrderBy(d => d.SortOrder).ToList();

    /// <summary>Die gewählte Audio-Quelle. Ohne gespeicherte Quelle entsteht eine, die dem Windows-Standardgerät folgt.</summary>
    public CaptureProfile ActiveCaptureProfile()
    {
        var profile = CaptureProfiles.FirstOrDefault(p => p.Id == ActiveCaptureProfileId) ?? CaptureProfiles.FirstOrDefault();
        if (profile is null) CaptureProfiles.Add(profile = new CaptureProfile());
        ActiveCaptureProfileId = profile.Id;
        return profile;
    }

    public IDeviceEntry? FindDevice(DeviceKey key) => Devices(key.Kind).FirstOrDefault(d => d.Key == key);

    public void RemoveDevice(DeviceKey key)
    {
        switch (FindDevice(key))
        {
            case PersistedPlayer p: Players.Remove(p); break;
            case PersistedDlnaRenderer d: DlnaRenderers.Remove(d); break;
            case PersistedAirPlayDevice a: AirPlayDevices.Remove(a); break;
        }
    }

    /// <summary>Letzte Position/Größe des Settings-Fensters.</summary>
    public WindowPlacement SettingsWindow { get; set; } = new();

    /// <summary>Letzte Position des Quick-Popups. Größe ist fix.</summary>
    public WindowPlacement QuickPopupPlacement { get; set; } = new();

    /// <summary>
    /// Pin-Icon im Mini-Fenster: wenn true, bleibt das Mini-Fenster immer im Vordergrund
    /// (Always-on-top). Der Auto-Hide-bei-Fokus-Verlust ist generell aus — das Fenster
    /// bleibt also offen, egal wohin der User klickt. Pin steuert nur noch die Z-Order.
    /// </summary>
    public bool QuickPopupSticky { get; set; }

    /// <summary>Beim letzten Beenden war das Mini-Fenster offen? Wird beim Start ausgewertet,
    /// um es automatisch wieder hochzufahren. Wird vom Schließen-Button und vom
    /// „Mini-Fenster anzeigen"-Toggle in Allgemein gepflegt.</summary>
    public bool QuickPopupOpen { get; set; }

    /// <summary>Wird beim Beenden auf den aktuellen Streaming-Zustand gesetzt; beim Start
    /// zusammen mit <see cref="GeneralSettings.ResumePlaybackOnStart"/> ausgewertet.</summary>
    public bool WasStreamingAtExit { get; set; }
}

public sealed class PersistedAirPlayDevice : IDeviceEntry
{
    public required string Id { get; set; }
    public required string FriendlyName { get; set; }
    public required string Host { get; set; }
    public int Port { get; set; }
    /// <summary>Siehe <see cref="AirPlayDevice.EncryptionTypes"/>.</summary>
    public string? EncryptionTypes { get; set; }
    public string? Model { get; set; }
    public DateTimeOffset? LastSeenUtc { get; set; }
    public string? CustomName { get; set; }
    public bool IsEnabled { get; set; } = true;
    /// <summary>Lautsprecher-Toggle = Stream läuft auf diesem Empfänger mit.</summary>
    public bool IsPlayActive { get; set; }
    public int VolumePercent { get; set; } = 50;
    public int SortOrder { get; set; }

    DeviceKey IDeviceEntry.Key => new(DeviceKind.AirPlay, Id);
    string IDeviceEntry.OriginalName => FriendlyName;
    bool IDeviceEntry.IsActive { get => IsPlayActive; set => IsPlayActive = value; }
    int IDeviceEntry.Volume { get => VolumePercent; set => VolumePercent = value; }
}

public sealed class PersistedDlnaRenderer : IDeviceEntry
{
    public required string Udn { get; set; }
    public required string FriendlyName { get; set; }
    public required string AvTransportControlUrl { get; set; }
    public string? RenderingControlUrl { get; set; }
    public string? Manufacturer { get; set; }
    public string? ModelName { get; set; }
    public DateTimeOffset? LastSeenUtc { get; set; }
    public string? CustomName { get; set; }
    public bool IsEnabled { get; set; } = true;
    /// <summary>Lautsprecher-Toggle = Stream läuft auf diesem Renderer mit.</summary>
    public bool IsPlayActive { get; set; }
    public int VolumePercent { get; set; } = 50;
    public int SortOrder { get; set; }

    DeviceKey IDeviceEntry.Key => new(DeviceKind.Dlna, Udn);
    string IDeviceEntry.OriginalName => FriendlyName;
    bool IDeviceEntry.IsActive { get => IsPlayActive; set => IsPlayActive = value; }
    int IDeviceEntry.Volume { get => VolumePercent; set => VolumePercent = value; }
}

/// <summary>
/// Position und Größe eines Fensters in Pixeln (DPI-abhängig). Felder sind nullable —
/// null bedeutet "noch nie gespeichert", dann nimmt das Fenster Default-Werte.
/// </summary>
public sealed class WindowPlacement
{
    public int? X { get; set; }
    public int? Y { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
}
