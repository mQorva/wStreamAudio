using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using wStreamAudio.Core.Abstractions;

namespace wStreamAudio.Infrastructure.Firewall;

/// <summary>
/// Setzt eine eingehende TCP-Regel via netsh. Erfordert Admin-Rechte —
/// wir starten netsh elevated; bei Ablehnung gibt es nur ein Log-Warning.
/// </summary>
public sealed class NetshFirewallService : IFirewallService
{
    private readonly ILogger<NetshFirewallService> _log;
    public NetshFirewallService(ILogger<NetshFirewallService> log) { _log = log; }

    public async Task EnsureInboundRuleAsync(string ruleName, int port, CancellationToken ct = default)
    {
        // Lesen braucht keine Administratorrechte. Nur wenn für diesen Port noch keine Regel existiert, fragt Windows nach.
        if (await IsPortAllowedAsync(ruleName, port, ct).ConfigureAwait(false)) return;

        // Programmbasierte Regel auf die Exe — robuster als rein port-basiert, weil Windows
        // dann auch den App-Firewall-Popup beim ersten Listen unterdrückt. Plus zusätzlich
        // den konkreten TCP-Port erlauben, falls jemand explizit nach Port filtert.
        var exePath = Environment.ProcessPath ?? string.Empty;
        var args = string.IsNullOrEmpty(exePath)
            ? $"advfirewall firewall add rule name=\"{ruleName}\" dir=in action=allow protocol=TCP localport={port} profile=any"
            : $"advfirewall firewall add rule name=\"{ruleName}\" dir=in action=allow protocol=TCP localport={port} profile=any program=\"{exePath}\"";

        RunNetshElevated(args, ct);
    }

    private static async Task<bool> IsPortAllowedAsync(string ruleName, int port, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo("netsh", $"advfirewall firewall show rule name=\"{ruleName}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p is null) return false;
            var output = await p.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
            return p.ExitCode == 0 && ListsPort(output, port);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Die Feldnamen sind übersetzt, daher zählt nur der Wert hinter dem Doppelpunkt.</summary>
    internal static bool ListsPort(string netshOutput, int port)
        => Regex.IsMatch(netshOutput, $@"^[^:\r\n]+:\s+(?:\d+,)*{port}(?:,\d+)*\s*$", RegexOptions.Multiline);

    private void RunNetshElevated(string args, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo("netsh", args)
            {
                UseShellExecute = true,
                Verb = "runas",
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            using var p = Process.Start(psi);
            p?.WaitForExit(5000);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Firewall-Regel konnte nicht gesetzt werden — manuell ausführen: netsh {Args}", args);
        }
    }
}
