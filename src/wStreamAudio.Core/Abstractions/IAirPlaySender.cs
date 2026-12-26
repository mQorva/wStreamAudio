using wStreamAudio.Core.Models;

namespace wStreamAudio.Core.Abstractions;

/// <summary>AirPlay-1-Sender (RAOP) mit einer eigenen Verbindung je Empfänger.</summary>
public interface IAirPlaySender
{
    /// <summary>Baut die Verbindung auf und beginnt mit der angegebenen Lautstärke (0..100).</summary>
    Task PlayAsync(AirPlayDevice device, int volumePercent, CancellationToken ct = default);

    Task StopAsync(AirPlayDevice device, CancellationToken ct = default);

    /// <summary>Lautstärke 0..100 einer laufenden Verbindung. Ohne Verbindung passiert nichts.</summary>
    Task SetVolumeAsync(AirPlayDevice device, int volumePercent, CancellationToken ct = default);

    /// <summary>Verteilt einen Block 16-bit-Stereo-PCM an alle Verbindungen.</summary>
    void PushPcmFrame(ReadOnlySpan<byte> pcm16LeStereo, int sampleRate);
}
