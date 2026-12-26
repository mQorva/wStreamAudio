namespace wStreamAudio.Core.Models;

/// <summary>Weg, über den ein Wiedergabegerät angesteuert wird.</summary>
public enum DeviceKind { Lms, Dlna, AirPlay }

public readonly record struct DeviceKey(DeviceKind Kind, string Id);

/// <summary>Gemeinsame Sicht auf die gespeicherten Geräte aller drei Dienste.</summary>
public interface IDeviceEntry
{
    DeviceKey Key { get; }
    string OriginalName { get; }
    string? CustomName { get; set; }
    /// <summary>Gerät wird verwendet: Es erscheint im Mini-Fenster und kann mitspielen.</summary>
    bool IsEnabled { get; set; }
    /// <summary>Der Stream läuft auf diesem Gerät mit.</summary>
    bool IsActive { get; set; }
    int Volume { get; set; }
    int SortOrder { get; set; }
    DateTimeOffset? LastSeenUtc { get; set; }

    string DisplayName => string.IsNullOrEmpty(CustomName) ? OriginalName : CustomName;
}
