namespace wStreamAudio.Core.Models;

/// <summary>Ein per mDNS/Bonjour gefundener AirPlay-1-Empfänger (Dienst <c>_raop._tcp</c>).</summary>
public sealed class AirPlayDevice
{
    /// <summary>Kennung aus dem RAOP-Dienstnamen (Teil vor dem „@", in der Regel die MAC-Adresse).</summary>
    public required string Id { get; init; }
    public required string FriendlyName { get; init; }
    public required string Host { get; init; }
    public int Port { get; init; }
    /// <summary>Unterstützte Verschlüsselungen aus dem TXT-Feld „et", z.B. „0,1" (0 = keine, 1 = RSA, 4 = MFi).</summary>
    public string? EncryptionTypes { get; init; }
    public string? Model { get; init; }
}
