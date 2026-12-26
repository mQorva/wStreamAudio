namespace wStreamAudio.Core.Models;

/// <summary>Audio-Quelle: ein Windows-Wiedergabegerät, dessen Ton abgegriffen wird.</summary>
public sealed class CaptureProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Leer = automatisch angelegte Quelle, die Oberfläche zeigt dafür einen übersetzten Namen.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Wenn true, folgt die Quelle dem Windows-Standardgerät.</summary>
    public bool FollowDefaultEndpoint { get; set; } = true;

    /// <summary>Endpoint-ID des fest gewählten Geräts (nur ohne <see cref="FollowDefaultEndpoint"/>).</summary>
    public string? EndpointId { get; set; }

    /// <summary>Anzeigename zur Wiedererkennung, wenn das Gerät gerade nicht erreichbar ist.</summary>
    public string? EndpointDisplayName { get; set; }
}
