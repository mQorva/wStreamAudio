using wStreamAudio.Core.Models;

namespace wStreamAudio.Core.Abstractions;

/// <summary>Zugriff auf den LMS. Die Adresse kommt bei jeder Anfrage aus den Einstellungen; Fehler werden geworfen.</summary>
public interface ILmsClient
{
    Task<LmsConnectionTestResult> TestConnectionAsync(string host, int port, CancellationToken ct = default);
    Task<IReadOnlyList<PlayerSnapshot>> GetPlayersAsync(CancellationToken ct = default);
    Task PowerOnAsync(string playerId, CancellationToken ct = default);
    Task SetVolumeAsync(string playerId, int volume, CancellationToken ct = default);
    /// <summary>Nimmt <paramref name="playerId"/> in die Gruppe von <paramref name="masterId"/> auf.</summary>
    Task SyncAsync(string masterId, string playerId, CancellationToken ct = default);
    Task UnsyncAsync(string playerId, CancellationToken ct = default);
    Task PlayUrlAsync(string playerId, string url, CancellationToken ct = default);
    Task StopAsync(string playerId, CancellationToken ct = default);
}

public enum LmsConnectionStatus { Connected, InvalidAddress, Timeout, Unreachable, NotAnLms }

public readonly record struct LmsConnectionTestResult(LmsConnectionStatus Status, string? Detail = null);
