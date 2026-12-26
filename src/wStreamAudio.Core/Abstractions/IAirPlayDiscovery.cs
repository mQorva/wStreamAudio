using wStreamAudio.Core.Models;

namespace wStreamAudio.Core.Abstractions;

/// <summary>Findet AirPlay-1-Empfänger per mDNS/Bonjour.</summary>
public interface IAirPlayDiscovery
{
    /// <summary>Sucht bis zum Ablauf der Frist und liefert dann alle Empfänger.</summary>
    Task<IReadOnlyList<AirPlayDevice>> DiscoverAsync(TimeSpan? timeout = null, CancellationToken ct = default);
}
