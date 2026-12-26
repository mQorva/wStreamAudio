namespace wStreamAudio.Core.Models;

/// <summary>Gespeicherte Einstellungen eines LMS-Players, erkannt an seiner MAC-Adresse.</summary>
public sealed class PersistedPlayer : IDeviceEntry
{
    /// <summary>LMS-Player-ID (MAC, z.B. "00:04:20:11:22:33").</summary>
    public required string Id { get; set; }

    /// <summary>Vom LMS gemeldeter Name beim letzten Abruf.</summary>
    public string? LastSeenName { get; set; }

    public string? CustomName { get; set; }

    /// <summary>LMS-Lautstärke in Prozent.</summary>
    public int TrimPercent { get; set; } = Defaults.PlayerVolume;

    public DateTimeOffset? LastSeenUtc { get; set; }

    /// <summary>Der Stream läuft auf diesem Player mit.</summary>
    public bool InActiveSyncGroup { get; set; }

    /// <summary>Player läuft auf demselben Rechner wie wStreamAudio. Das wäre eine Tonschleife, daher ausgeblendet.</summary>
    public bool IsLocalDevice { get; set; }

    public bool IsEnabled { get; set; } = true;

    public int SortOrder { get; set; }

    DeviceKey IDeviceEntry.Key => new(DeviceKind.Lms, Id);
    string IDeviceEntry.OriginalName => LastSeenName ?? Id;
    bool IDeviceEntry.IsActive { get => InActiveSyncGroup; set => InActiveSyncGroup = value; }
    int IDeviceEntry.Volume { get => TrimPercent; set => TrimPercent = value; }
}
