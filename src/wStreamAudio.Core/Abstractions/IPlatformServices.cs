namespace wStreamAudio.Core.Abstractions;

/// <summary>Stummschaltung des Windows-Standardgeräts. Sie wird auf die LMS-Player gespiegelt.</summary>
public interface ISystemMute
{
    bool IsMuted { get; }
    event EventHandler? Changed;
}

public interface IAutostartService
{
    bool IsEnabled();
    void SetEnabled(bool enabled);
}

public interface ISingleInstance : IDisposable
{
    bool IsFirstInstance { get; }
    /// <summary>
    /// Versucht, der laufenden Instanz <paramref name="command"/> zu schicken.
    /// true = Signal angekommen; false = laufende Instanz nicht erreichbar (Zombie / hängt).
    /// In dem Fall darf die neue Instanz übernehmen.
    /// </summary>
    Task<bool> SignalRunningInstanceAsync(string command, CancellationToken ct = default);
    event EventHandler<string>? CommandReceived;
    Task StartListeningAsync(CancellationToken ct = default);
}

public interface IFirewallService
{
    Task EnsureInboundRuleAsync(string ruleName, int port, CancellationToken ct = default);
}
