using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;

namespace wStreamAudio.Infrastructure.Lms;

/// <summary>
/// LMS-JSON-RPC-Client. LMS hört auf POST /jsonrpc.js mit Body
/// {"id":1,"method":"slim.request","params":[playerid,[command,args...]]}.
/// </summary>
public sealed class LmsJsonRpcClient : ILmsClient
{
    private readonly HttpClient _http;
    private readonly ISettingsService _settings;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public LmsJsonRpcClient(HttpClient http, ISettingsService settings)
    {
        _http = http;
        _http.Timeout = TimeSpan.FromSeconds(8);
        _settings = settings;
    }

    public async Task<LmsConnectionTestResult> TestConnectionAsync(string host, int port, CancellationToken ct = default)
    {
        if (!TryBuildBaseUri(host, port, out var baseUri)) return new(LmsConnectionStatus.InvalidAddress);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var answer = await SendAsync(baseUri!, string.Empty, ["version", "?"], timeout.Token).ConfigureAwait(false);
            return answer.TryGetProperty("result", out var result) && result.TryGetProperty("_version", out var version)
                ? new(LmsConnectionStatus.Connected, version.ToString())
                : new(LmsConnectionStatus.NotAnLms);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(LmsConnectionStatus.Timeout); }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status) { return new(LmsConnectionStatus.NotAnLms, $"HTTP {(int)status}"); }
        catch (HttpRequestException ex) { return new(LmsConnectionStatus.Unreachable, ex.InnerException?.Message ?? ex.Message); }
        catch (JsonException) { return new(LmsConnectionStatus.NotAnLms); }
    }

    private static bool TryBuildBaseUri(string host, int port, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(host) || port is <= 0 or > 65535) return false;

        // Toleriere Eingaben wie "http://192.168.1.10", "192.168.1.10/", "http://lms.local:9000".
        var raw = host.Trim();
        if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) raw = raw[7..];
        else if (raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) raw = raw[8..];
        var slash = raw.IndexOf('/');
        if (slash >= 0) raw = raw[..slash];
        var colon = raw.IndexOf(':');
        if (colon >= 0) raw = raw[..colon];
        raw = raw.Trim();
        return raw.Length > 0 && Uri.TryCreate($"http://{raw}:{port}/", UriKind.Absolute, out uri);
    }

    public async Task<IReadOnlyList<PlayerSnapshot>> GetPlayersAsync(CancellationToken ct = default)
    {
        // serverstatus liefert players[] mit playerid, name, connected, isplaying, ip.
        var resp = await SendAsync(string.Empty, ["serverstatus", "0", "999"], ct).ConfigureAwait(false);
        var list = new List<PlayerSnapshot>();

        if (resp.TryGetProperty("result", out var result) &&
            result.TryGetProperty("players_loop", out var loop) &&
            loop.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in loop.EnumerateArray())
            {
                var id = p.TryGetProperty("playerid", out var pid) ? pid.GetString() ?? string.Empty : string.Empty;
                var name = p.TryGetProperty("name", out var nm) ? nm.GetString() ?? id : id;
                var connected = ReadInt(p, "connected") == 1;
                var playing = ReadInt(p, "isplaying") == 1;
                // LMS liefert "ip" als "192.168.1.42:36918" — nur die Adresse vor dem Port behalten.
                string? ip = null;
                if (p.TryGetProperty("ip", out var ipEl) && ipEl.GetString() is { } rawIp && rawIp.Length > 0)
                {
                    var colon = rawIp.IndexOf(':');
                    ip = colon > 0 ? rawIp[..colon] : rawIp;
                }
                list.Add(new PlayerSnapshot
                {
                    Id = id,
                    Name = name.Trim(),
                    IsConnected = connected,
                    IsPlaying = playing,
                    Ip = ip,
                });
            }
        }

        return list;
    }

    private static int ReadInt(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v)) return 0;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetInt32(),
            JsonValueKind.String => int.TryParse(v.GetString(), out var n) ? n : 0,
            _ => 0
        };
    }

    public Task PowerOnAsync(string playerId, CancellationToken ct = default)
        => SendAsync(playerId, ["power", "1"], ct);

    public Task SetVolumeAsync(string playerId, int volume, CancellationToken ct = default)
        => SendAsync(playerId, ["mixer", "volume", Math.Clamp(volume, 0, 100).ToString()], ct);

    // Der angesprochene Player ist das Mitglied der bestehenden Gruppe, der Parameter der Player, der dazukommt.
    public Task SyncAsync(string masterId, string playerId, CancellationToken ct = default)
        => SendAsync(masterId, ["sync", playerId], ct);

    public Task UnsyncAsync(string playerId, CancellationToken ct = default)
        => SendAsync(playerId, ["sync", "-"], ct);

    public Task PlayUrlAsync(string playerId, string url, CancellationToken ct = default)
        => SendAsync(playerId, ["playlist", "play", url], ct);

    public Task StopAsync(string playerId, CancellationToken ct = default)
        => SendAsync(playerId, ["stop"], ct);

    private Task<JsonElement> SendAsync(string playerId, IReadOnlyList<string> command, CancellationToken ct)
    {
        var lms = _settings.Current.Lms;
        return TryBuildBaseUri(lms.Host, lms.Port, out var baseUri)
            ? SendAsync(baseUri!, playerId, command, ct)
            : throw new InvalidOperationException("LMS-Adresse ist ungültig.");
    }

    private async Task<JsonElement> SendAsync(Uri baseUri, string playerId, IReadOnlyList<string> command, CancellationToken ct)
    {
        var payload = new { id = 1, method = "slim.request", @params = new object[] { playerId, command } };
        using var resp = await _http.PostAsJsonAsync(new Uri(baseUri, "jsonrpc.js"), payload, JsonOpts, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, default, ct).ConfigureAwait(false);
        return doc.RootElement.Clone();
    }
}
