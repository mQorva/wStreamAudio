using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Infrastructure.Audio;

namespace wStreamAudio.Infrastructure.AirPlay;

/// <summary>
/// AirPlay-1-Sender (RAOP): RTSP für die Steuerung, RTP über UDP für den Ton. Gesendet wird unkomprimiertes
/// ALAC mit 44,1 kHz und 16 Bit, ohne Verschlüsselung oder mit RSA/AES, falls der Empfänger es verlangt.
/// Nicht enthalten: AirPlay 2 mit Pairing (HomePod, Apple TV) und das erneute Senden verlorener Pakete.
/// </summary>
public sealed class RaopSender : IAirPlaySender, IAsyncDisposable
{
    /// <summary>Öffentlicher AirPort-Express-Schlüssel, mit dem der AES-Sitzungsschlüssel verschlüsselt wird.</summary>
    internal const string AirPortExpressPublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA59dE8qLieItsH1WgjrcF
        RKj6eUWqi+bGLOX1HL3U3GhC/j0Qg90u3sG/1CUtwC5vOYvfDmFI6oSFXi5ELabW
        JmT2dKHzBJKa3k9ok+8t9ucRqMd6DZHJ2YCCLlDRKSKv6kDqnw4UwPdpOMXziC/A
        Mj3Z/lUVX1G7WSHCAWKf1zNS1eLvqr+boEjXuBOitnZ/bDzPHrTOZz0Dew0uowxf
        /+sG+NCK3eQJVxqcaJ/vEHKIVd2M+5qL71yJQ+87X6oV3eaYvt3zWZYD6z5vYTcr
        tij2VZ9Zmni/UAaHqn9JdsBWLUEpVviYnhimNVvYFZeCXg/IdTQ+x4IRdiXNv5hE
        ewIDAQAB
        -----END PUBLIC KEY-----
        """;

    // RAOP-Konstanten — fest verdrahtet, weil Empfänger das so erwarten.
    private const int RaopSampleRate = 44100;
    private const int FramesPerPacket = 352;          // Samples pro Kanal
    private const int BytesPerPacket = FramesPerPacket * 4;
    private const int RtpHeaderLen = 12;
    private const byte RtpPayloadType = 96;
    /// <summary>Vorlauf in Samples, den der Empfänger puffert (1 Sekunde).</summary>
    private const uint LatencyFrames = 44100;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);

    private readonly ILogger<RaopSender> _log;
    private readonly ConcurrentDictionary<string, RaopSession> _sessions = new(StringComparer.OrdinalIgnoreCase);

    public RaopSender(ILogger<RaopSender> log)
    {
        _log = log;
    }

    public async Task PlayAsync(AirPlayDevice device, int volumePercent, CancellationToken ct = default)
    {
        if (_sessions.ContainsKey(device.Id))
        {
            _log.LogDebug("RAOP: Session zu {Host} läuft bereits", device.Host);
            return;
        }
        var session = new RaopSession(device, _log);
        try
        {
            await session.OpenAsync(volumePercent, ct).ConfigureAwait(false);
            _sessions[device.Id] = session;
            _log.LogInformation("RAOP: Stream gestartet zu {Name} @ {Host}:{Port}",
                device.FriendlyName, device.Host, device.Port);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "RAOP: Verbindung zu {Name} @ {Host}:{Port} fehlgeschlagen",
                device.FriendlyName, device.Host, device.Port);
            try { await session.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            throw;
        }
    }

    public async Task StopAsync(AirPlayDevice device, CancellationToken ct = default)
    {
        if (_sessions.TryRemove(device.Id, out var session))
        {
            try { await session.CloseAsync(ct).ConfigureAwait(false); }
            catch (Exception ex) { _log.LogDebug(ex, "RAOP: Fehler beim Schließen von {Host}", device.Host); }
            await session.DisposeAsync().ConfigureAwait(false);
            _log.LogInformation("RAOP: Stream beendet zu {Name}", device.FriendlyName);
        }
    }

    public async Task SetVolumeAsync(AirPlayDevice device, int volumePercent, CancellationToken ct = default)
    {
        if (!_sessions.TryGetValue(device.Id, out var session)) return;
        try { await session.SetVolumeAsync(volumePercent, ct).ConfigureAwait(false); }
        catch (Exception ex) { _log.LogDebug(ex, "RAOP: SetVolume an {Host} fehlgeschlagen", device.Host); }
    }

    public void PushPcmFrame(ReadOnlySpan<byte> pcm16LeStereo, int sampleRate)
    {
        // Falls keine Sessions aktiv sind — nichts tun. Stark heißer Pfad.
        if (_sessions.IsEmpty) return;
        // Kopie für die Sessions (jede hat ihren eigenen Ring-Puffer + Send-Thread).
        // Wir kopieren EINMAL und teilen das Array — Sessions lesen nur.
        var copy = pcm16LeStereo.ToArray();
        foreach (var s in _sessions.Values)
        {
            s.Enqueue(copy, sampleRate);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var s in _sessions.Values)
        {
            try { await s.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
        }
        _sessions.Clear();
    }

    // ============================================================
    // Eine konkrete Session — eine RTSP-Verbindung + UDP-Audio-Sender.
    // ============================================================
    private sealed class RtspStatusException(string message) : Exception(message);

    private sealed class RaopSession : IAsyncDisposable
    {
        private readonly AirPlayDevice _device;
        private readonly ILogger _log;
        private readonly byte[] _aesKey = RandomNumberGenerator.GetBytes(16);
        private readonly byte[] _aesIv = RandomNumberGenerator.GetBytes(16);
        private readonly string _clientInstance;
        private readonly string _dacpId;
        private readonly string _activeRemote;
        private readonly Channel<(byte[] Pcm, int SampleRate)> _audioQueue;
        private readonly CancellationTokenSource _cts = new();

        private TcpClient? _rtsp;
        private NetworkStream? _rtspStream;
        private int _cseq;
        private string? _sessionCookie;
        private int _serverAudioPort;
        private int _serverControlPort;
        private int _serverTimingPort;
        private int _localAudioPort;
        private int _localControlPort;
        private int _localTimingPort;
        private UdpClient? _audioUdp;
        private UdpClient? _controlUdp;
        private UdpClient? _timingUdp;
        private IPEndPoint? _audioEndpoint;
        private readonly uint _ssrc = (uint)RandomNumberGenerator.GetInt32(int.MinValue, int.MaxValue);
        private ushort _sequence;
        private uint _rtpTimestamp;
        private Task? _senderTask;
        private Task? _timingTask;
        private byte[] _carry = [];
        private readonly LinearResampler _resampler = new();
        private readonly SemaphoreSlim _rtspLock = new(1, 1);
        private readonly bool _encrypt;
        private IPEndPoint? _controlEndpoint;
        private bool _firstPacket = true;
        private uint _framesSinceSync;

        public RaopSession(AirPlayDevice device, ILogger log)
        {
            _device = device;
            _log = log;
            // Unverschlüsselt ist der gemeinsame Nenner. RSA nur, wenn der Empfänger nichts anderes anbietet.
            var types = device.EncryptionTypes?.Split(',', StringSplitOptions.TrimEntries) ?? [];
            _encrypt = types.Contains("1") && !types.Contains("0");
            _clientInstance = RandomHex(8);
            _dacpId = RandomHex(8);
            _activeRemote = RandomNumberGenerator.GetInt32(1, int.MaxValue).ToString(CultureInfo.InvariantCulture);
            // Größerer Puffer — bei Aussetzern (Discovery o.ä.) verlieren wir nicht sofort Audio.
            _audioQueue = Channel.CreateBounded<(byte[], int)>(new BoundedChannelOptions(64)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            });
        }

        public async Task OpenAsync(int volumePercent, CancellationToken ct)
        {
            _rtsp = new TcpClient();
            _rtsp.NoDelay = true;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(RequestTimeout);
                try { await _rtsp.ConnectAsync(_device.Host, _device.Port, timeout.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("Zeitüberschreitung beim Verbinden."); }
            }
            _rtspStream = _rtsp.GetStream();
            _log.LogDebug("RAOP: TCP verbunden zu {Host}:{Port}", _device.Host, _device.Port);

            // UDP-Sockets vorbereiten — die Ports brauchen wir im SETUP-Header.
            _audioUdp = new UdpClient(0, AddressFamily.InterNetwork);
            _controlUdp = new UdpClient(0, AddressFamily.InterNetwork);
            _timingUdp = new UdpClient(0, AddressFamily.InterNetwork);
            _localAudioPort = ((IPEndPoint)_audioUdp.Client.LocalEndPoint!).Port;
            _localControlPort = ((IPEndPoint)_controlUdp.Client.LocalEndPoint!).Port;
            _localTimingPort = ((IPEndPoint)_timingUdp.Client.LocalEndPoint!).Port;

            // Manche Empfänger fragen die Uhrzeit schon während des Aufbaus ab.
            _timingTask = Task.Run(() => TimingLoopAsync(_cts.Token));

            // 1) OPTIONS — gibt Empfänger Gelegenheit, Challenge-Response zu fordern.
            await SendRtspAsync("OPTIONS", "*", null, null, ct).ConfigureAwait(false);

            // Empfänger mit Verschlüsselungstyp 4 erwarten vor dem Ton einen Schlüsselaustausch. Ein beliebiger
            // 32-Byte-Wert ist ein gültiger Curve25519-Schlüssel; die Antwort wird für AirPlay 1 nicht gebraucht.
            if (_device.EncryptionTypes?.Split(',').Contains("4") == true)
            {
                byte[] body = [1, .. RandomNumberGenerator.GetBytes(32)];
                try { await SendRtspAsync("POST", "/auth-setup", new Dictionary<string, string> { ["Content-Type"] = "application/octet-stream" }, body, ct).ConfigureAwait(false); }
                catch (RtspStatusException ex) { _log.LogDebug(ex, "RAOP: auth-setup abgelehnt"); }
            }

            // 2) ANNOUNCE beschreibt Format und gegebenenfalls Verschlüsselung.
            var sdp = BuildSdp();
            var extraAnnounce = new Dictionary<string, string>
            {
                ["Content-Type"] = "application/sdp",
            };
            await SendRtspAsync("ANNOUNCE", $"rtsp://{_device.Host}/{_clientInstance}", extraAnnounce, Encoding.UTF8.GetBytes(sdp), ct).ConfigureAwait(false);

            // 3) SETUP — UDP-Transport aushandeln.
            var transport = $"RTP/AVP/UDP;unicast;interleaved=0-1;mode=record;" +
                            $"control_port={_localControlPort};timing_port={_localTimingPort}";
            var extraSetup = new Dictionary<string, string> { ["Transport"] = transport };
            var setupResp = await SendRtspAsync("SETUP", $"rtsp://{_device.Host}/{_clientInstance}", extraSetup, null, ct).ConfigureAwait(false);
            ParseSetupResponse(setupResp);

            if (_serverAudioPort == 0)
            {
                throw new InvalidOperationException("RAOP-SETUP: server_port fehlt in der Antwort.");
            }
            var ip = ((IPEndPoint)_rtsp.Client.RemoteEndPoint!).Address.MapToIPv4();
            _audioEndpoint = new IPEndPoint(ip, _serverAudioPort);
            if (_serverControlPort > 0) _controlEndpoint = new IPEndPoint(ip, _serverControlPort);

            // 4) RECORD — der Empfänger erwartet ab jetzt RTP.
            _sequence = (ushort)RandomNumberGenerator.GetInt32(0, 65535);
            _rtpTimestamp = (uint)RandomNumberGenerator.GetInt32(0, int.MaxValue);
            var rtpInfo = $"seq={_sequence};rtptime={_rtpTimestamp}";
            var extraRecord = new Dictionary<string, string>
            {
                ["Range"] = "npt=0-",
                ["RTP-Info"] = rtpInfo,
            };
            await SendRtspAsync("RECORD", $"rtsp://{_device.Host}/{_clientInstance}", extraRecord, null, ct).ConfigureAwait(false);

            await SetVolumeAsync(volumePercent, ct).ConfigureAwait(false);

            // Audio-Sender starten.
            _senderTask = Task.Run(() => SendLoopAsync(_cts.Token));
        }

        public async Task CloseAsync(CancellationToken ct)
        {
            _cts.Cancel();
            try
            {
                if (_rtspStream is not null)
                {
                    await SendRtspAsync("TEARDOWN", $"rtsp://{_device.Host}/{_clientInstance}", null, null, ct).ConfigureAwait(false);
                }
            }
            catch { /* Empfänger oft schon weg */ }
        }

        public async Task SetVolumeAsync(int percent, CancellationToken ct)
        {
            var clamped = Math.Clamp(percent, 0, 100);
            double db = clamped == 0 ? -144.0 : -30.0 + (clamped / 100.0) * 30.0;
            var body = "volume: " + db.ToString("0.000000", CultureInfo.InvariantCulture) + "\r\n";
            var extra = new Dictionary<string, string> { ["Content-Type"] = "text/parameters" };
            await SendRtspAsync("SET_PARAMETER", $"rtsp://{_device.Host}/{_clientInstance}", extra, Encoding.UTF8.GetBytes(body), ct).ConfigureAwait(false);
        }

        public void Enqueue(byte[] pcmStereo16, int sampleRate) => _audioQueue.Writer.TryWrite((pcmStereo16, sampleRate));

        private async Task SendLoopAsync(CancellationToken ct)
        {
            try
            {
                var reader = _audioQueue.Reader;
                while (!ct.IsCancellationRequested)
                {
                    var (pcm, sampleRate) = await reader.ReadAsync(ct).ConfigureAwait(false);
                    byte[] data = [.. _carry, .. _resampler.Process(pcm, sampleRate, RaopSampleRate)];
                    var offset = 0;
                    for (; data.Length - offset >= BytesPerPacket; offset += BytesPerPacket)
                        SendOnePacket(data.AsSpan(offset, BytesPerPacket));
                    _carry = data[offset..];
                }
            }
            catch (OperationCanceledException) { /* normal */ }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "RAOP send-loop für {Host} abgebrochen", _device.Host);
            }
        }

        private void SendOnePacket(ReadOnlySpan<byte> pcm)
        {
            if (_firstPacket || _framesSinceSync >= RaopSampleRate) SendSync();

            var payload = AlacFrame.Encode(pcm);
            if (_encrypt)
            {
                // Nur volle 16-Byte-Blöcke werden verschlüsselt, der Rest bleibt Klartext. Der IV beginnt je Paket neu.
                using var aes = Aes.Create();
                aes.Key = _aesKey;
                var full = payload.Length / 16 * 16;
                aes.EncryptCbc(payload.AsSpan(0, full), _aesIv, PaddingMode.None).CopyTo(payload, 0);
            }

            var packet = new byte[RtpHeaderLen + payload.Length];
            packet[0] = 0x80;
            packet[1] = (byte)(_firstPacket ? 0x80 | RtpPayloadType : RtpPayloadType);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), _sequence);
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4), _rtpTimestamp);
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8), _ssrc);
            payload.CopyTo(packet, RtpHeaderLen);
            Send(_audioUdp!, packet, _audioEndpoint!);

            _firstPacket = false;
            _sequence++;
            _rtpTimestamp += FramesPerPacket;
            _framesSinceSync += FramesPerPacket;
        }

        /// <summary>Ordnet dem laufenden RTP-Zeitstempel eine Uhrzeit zu. Ohne diese Angabe geben Empfänger keinen Ton aus.</summary>
        private void SendSync()
        {
            _framesSinceSync = 0;
            if (_controlEndpoint is null) return;
            var packet = new byte[20];
            packet[0] = (byte)(_firstPacket ? 0x90 : 0x80);
            packet[1] = 0xd4;
            packet[3] = 0x07;
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4), unchecked(_rtpTimestamp - LatencyFrames));
            BinaryPrimitives.WriteUInt64BigEndian(packet.AsSpan(8), NtpNow());
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(16), _rtpTimestamp);
            Send(_controlUdp!, packet, _controlEndpoint);
        }

        private void Send(UdpClient udp, byte[] packet, IPEndPoint target)
        {
            try { udp.Send(packet, packet.Length, target); }
            catch (SocketException ex) { _log.LogDebug(ex, "RAOP: Senden an {Target} fehlgeschlagen", target); }
        }

        private async Task TimingLoopAsync(CancellationToken ct)
        {
            // Der Empfänger gleicht seine Uhr mit unserer ab, dieselbe Uhr steckt in den Sync-Paketen.
            try
            {
                if (_timingUdp is null) return;
                while (!ct.IsCancellationRequested)
                {
                    var result = await _timingUdp.ReceiveAsync(ct).ConfigureAwait(false);
                    if (result.Buffer.Length < 32) continue;
                    var reply = new byte[32];
                    reply[0] = 0x80; reply[1] = 0xd3; reply[2] = 0x00; reply[3] = 0x07;
                    // Originate-Timestamp echo zurück (Bytes 24..31).
                    Buffer.BlockCopy(result.Buffer, 24, reply, 8, 8);
                    // Receive + Transmit-Timestamp = jetzt.
                    var now = NtpNow();
                    BinaryPrimitives.WriteUInt64BigEndian(reply.AsSpan(16, 8), now);
                    BinaryPrimitives.WriteUInt64BigEndian(reply.AsSpan(24, 8), now);
                    try { await _timingUdp.SendAsync(reply, reply.Length, result.RemoteEndPoint).ConfigureAwait(false); }
                    catch { /* ignore */ }
                }
            }
            catch (OperationCanceledException) { /* normal */ }
            catch (Exception ex) { _log.LogDebug(ex, "RAOP: timing-loop für {Host} beendet", _device.Host); }
        }

        private static ulong NtpNow()
        {
            // Unix-Epoche → NTP-Epoche (1900-01-01). 64-bit-Fixed-Point.
            const long unixToNtp = 2208988800L;
            var ticks = DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks;
            var seconds = (ulong)(ticks / TimeSpan.TicksPerSecond + unixToNtp);
            var fraction = ((ulong)(ticks % TimeSpan.TicksPerSecond) << 32) / TimeSpan.TicksPerSecond;
            return seconds << 32 | fraction;
        }

        private string BuildSdp()
        {
            var localIp = GetLocalIpFor(_device.Host);
            var sessionId = (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue);

            var sb = new StringBuilder();
            sb.Append($"v=0\r\n");
            sb.Append($"o=iTunes {sessionId} 0 IN IP4 {localIp}\r\n");
            sb.Append("s=iTunes\r\n");
            sb.Append($"c=IN IP4 {_device.Host}\r\n");
            sb.Append("t=0 0\r\n");
            sb.Append("m=audio 0 RTP/AVP 96\r\n");
            sb.Append("a=rtpmap:96 AppleLossless\r\n");
            sb.Append("a=fmtp:96 352 0 16 40 10 14 2 255 0 0 44100\r\n");
            if (_encrypt)
            {
                sb.Append($"a=rsaaeskey:{RsaEncryptAesKey(_aesKey)}\r\n");
                sb.Append($"a=aesiv:{Base64NoPad(_aesIv)}\r\n");
            }
            return sb.ToString();
        }

        private static string GetLocalIpFor(string remoteHost)
        {
            try
            {
                using var u = new UdpClient();
                u.Connect(remoteHost, 65530);
                var ep = (IPEndPoint)u.Client.LocalEndPoint!;
                return ep.Address.ToString();
            }
            catch { return "0.0.0.0"; }
        }

        private static string RsaEncryptAesKey(byte[] aesKey)
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(AirPortExpressPublicKeyPem.AsSpan());
            var encrypted = rsa.Encrypt(aesKey, RSAEncryptionPadding.OaepSHA1);
            return Base64NoPad(encrypted);
        }

        private static string Base64NoPad(byte[] data) => Convert.ToBase64String(data).TrimEnd('=');

        private async Task<string> SendRtspAsync(string method, string uri, IDictionary<string, string>? extraHeaders, byte[]? body, CancellationToken ct)
        {
            // Lautstärke und Abbau können gleichzeitig kommen; Anfrage und Antwort gehören aber zusammen.
            await _rtspLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(RequestTimeout);
                try { return await ExchangeRtspAsync(method, uri, extraHeaders, body, timeout.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException($"Keine Antwort auf {method}."); }
            }
            finally { _rtspLock.Release(); }
        }

        private async Task<string> ExchangeRtspAsync(string method, string uri, IDictionary<string, string>? extraHeaders, byte[]? body, CancellationToken ct)
        {
            if (_rtspStream is null) throw new InvalidOperationException("RTSP stream is null");
            _cseq++;
            var sb = new StringBuilder();
            sb.Append(method).Append(' ').Append(uri).Append(" RTSP/1.0\r\n");
            sb.Append("CSeq: ").Append(_cseq).Append("\r\n");
            sb.Append("User-Agent: wStreamAudio/1.0\r\n");
            sb.Append("Client-Instance: ").Append(_clientInstance).Append("\r\n");
            sb.Append("DACP-ID: ").Append(_dacpId).Append("\r\n");
            sb.Append("Active-Remote: ").Append(_activeRemote).Append("\r\n");
            if (!string.IsNullOrEmpty(_sessionCookie))
                sb.Append("Session: ").Append(_sessionCookie).Append("\r\n");
            if (body is not null) sb.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            if (extraHeaders is not null)
            {
                foreach (var (k, v) in extraHeaders) sb.Append(k).Append(": ").Append(v).Append("\r\n");
            }
            sb.Append("\r\n");

            var headerBytes = Encoding.UTF8.GetBytes(sb.ToString());
            await _rtspStream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
            if (body is not null)
                await _rtspStream.WriteAsync(body, ct).ConfigureAwait(false);

            _log.LogDebug("RAOP → {Method} {Uri} (CSeq {Cseq})", method, uri, _cseq);

            var response = await ReadRtspResponseAsync(ct).ConfigureAwait(false);
            // Status-Line prüfen.
            var firstNewline = response.IndexOf("\r\n", StringComparison.Ordinal);
            var statusLine = firstNewline > 0 ? response[..firstNewline] : response;
            _log.LogDebug("RAOP ← {Status}", statusLine);
            if (!statusLine.Contains(" 200 "))
            {
                throw new RtspStatusException(statusLine.Length == 0 ? "Der Empfänger hat die Verbindung geschlossen." : $"{method}: {statusLine}");
            }
            // Session-Cookie aus jeder Antwort einsammeln.
            ExtractSession(response);
            return response;
        }

        private async Task<string> ReadRtspResponseAsync(CancellationToken ct)
        {
            if (_rtspStream is null) throw new InvalidOperationException();
            var buffer = new byte[4096];
            var sb = new StringBuilder();
            int contentLength = 0;
            int headerEnd = -1;

            while (true)
            {
                int read = await _rtspStream.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read <= 0) break;
                // Latin1 bildet jedes Byte auf ein Zeichen ab, damit Content-Length auch bei binären Antworten stimmt.
                sb.Append(Encoding.Latin1.GetString(buffer, 0, read));
                var text = sb.ToString();
                if (headerEnd < 0)
                {
                    headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (headerEnd > 0)
                    {
                        // Content-Length parsen.
                        foreach (var line in text[..headerEnd].Split("\r\n"))
                        {
                            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            {
                                if (int.TryParse(line.AsSpan("Content-Length:".Length).Trim(), out var cl)) contentLength = cl;
                            }
                        }
                    }
                }
                if (headerEnd > 0 && text.Length >= headerEnd + 4 + contentLength) break;
            }
            return sb.ToString();
        }

        private void ExtractSession(string response)
        {
            if (!string.IsNullOrEmpty(_sessionCookie)) return;
            foreach (var line in response.Split("\r\n"))
            {
                if (line.StartsWith("Session:", StringComparison.OrdinalIgnoreCase))
                {
                    var val = line["Session:".Length..].Trim();
                    var semi = val.IndexOf(';');
                    if (semi > 0) val = val[..semi];
                    _sessionCookie = val.Trim();
                    return;
                }
            }
        }

        private void ParseSetupResponse(string response)
        {
            foreach (var line in response.Split("\r\n"))
            {
                if (!line.StartsWith("Transport:", StringComparison.OrdinalIgnoreCase)) continue;
                var parts = line["Transport:".Length..].Split(';');
                foreach (var p in parts)
                {
                    var t = p.Trim();
                    if (t.StartsWith("server_port=", StringComparison.OrdinalIgnoreCase))
                        int.TryParse(t["server_port=".Length..], out _serverAudioPort);
                    else if (t.StartsWith("control_port=", StringComparison.OrdinalIgnoreCase))
                        int.TryParse(t["control_port=".Length..], out _serverControlPort);
                    else if (t.StartsWith("timing_port=", StringComparison.OrdinalIgnoreCase))
                        int.TryParse(t["timing_port=".Length..], out _serverTimingPort);
                }
            }
        }

        private static string RandomHex(int bytes)
        {
            var b = RandomNumberGenerator.GetBytes(bytes);
            return Convert.ToHexString(b);
        }

        public async ValueTask DisposeAsync()
        {
            try { _cts.Cancel(); } catch { /* ignore */ }
            try { _audioQueue.Writer.TryComplete(); } catch { /* ignore */ }
            if (_senderTask is not null) { try { await _senderTask.ConfigureAwait(false); } catch { } }
            if (_timingTask is not null) { try { await _timingTask.ConfigureAwait(false); } catch { } }
            _audioUdp?.Dispose();
            _controlUdp?.Dispose();
            _timingUdp?.Dispose();
            _rtspStream?.Dispose();
            _rtsp?.Dispose();
            _cts.Dispose();
            _rtspLock.Dispose();
        }
    }
}
