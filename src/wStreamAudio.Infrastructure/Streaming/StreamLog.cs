using wStreamAudio.Infrastructure.Logging;

namespace wStreamAudio.Infrastructure.Streaming;

/// <summary>Meldungen von Stream und Geräten, im App-Protokoll mit [stream] gekennzeichnet.</summary>
public static class StreamLog
{
    public static void Write(string message) => AppLogger.Append("[stream]", message);
}
