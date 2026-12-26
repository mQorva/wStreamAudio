namespace wStreamAudio.Core.Models;

/// <summary>Aktueller Zustand eines Players, wie ihn der LMS meldet (nicht gespeichert).</summary>
public sealed class PlayerSnapshot
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public bool IsConnected { get; init; }
    public bool IsPlaying { get; init; }
    /// <summary>IP-Adresse ohne Port. Daran wird ein Player auf dem eigenen Rechner erkannt.</summary>
    public string? Ip { get; init; }
}
