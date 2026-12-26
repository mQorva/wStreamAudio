using wStreamAudio.Core.Models;

namespace wStreamAudio.Core.Abstractions;

public interface IAudioCapture : IAsyncDisposable
{
    int SampleRate { get; }
    int Channels { get; }
    /// <summary>Endpoint, der gerade aufgenommen wird. Null, wenn keine Aufnahme läuft.</summary>
    string? EndpointId { get; }

    /// <summary>Startet die Aufnahme; eine laufende wird vorher beendet.</summary>
    Task StartAsync(CaptureProfile profile, CancellationToken ct = default);
    Task StopAsync(CancellationToken ct = default);

    /// <summary>Wird für jeden gelieferten PCM-Block aufgerufen (interleaved 16-bit).</summary>
    event EventHandler<AudioFrameEventArgs>? Frame;

    /// <summary>
    /// Spitzenpegel (0..1) je Kanal für die Anzeige, gedrosselt auf ~30 Hz.
    /// Selbst erzeugte Stille wird nicht gemeldet: So sieht man, ob echtes Audio fließt.
    /// </summary>
    event EventHandler<AudioLevelEventArgs>? LevelChanged;

    /// <summary>Windows hat die Aufnahme abgebrochen, z.B. weil das Gerät entfernt wurde.</summary>
    event EventHandler? Interrupted;
}

public sealed class AudioFrameEventArgs(byte[] buffer, int length) : EventArgs
{
    public byte[] Buffer { get; } = buffer;
    public int Length { get; } = length;
}

public sealed class AudioLevelEventArgs(float peakLeft, float peakRight) : EventArgs
{
    public float PeakLeft { get; } = peakLeft;
    public float PeakRight { get; } = peakRight;
}

public interface IAudioEndpointCatalog
{
    IReadOnlyList<AudioEndpointInfo> EnumerateRenderEndpoints();
    AudioEndpointInfo? GetDefaultRenderEndpoint();

    /// <summary>Standardgerät gewechselt oder ein Gerät kam hinzu bzw. fiel weg. Feuert auf einem Windows-Thread.</summary>
    event EventHandler? EndpointsChanged;
}

public sealed record AudioEndpointInfo(string Id, string DisplayName, bool IsDefault);
