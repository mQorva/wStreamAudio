using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;

namespace wStreamAudio.Infrastructure.Audio;

/// <summary>
/// EndpointLoopback-Capture: greift auf einem konkreten Render-Endpoint
/// (z.B. SPDIF) das abgespielte Audio ab, ohne den System-Default zu ändern.
/// Liefert 16-bit-PCM-Frames in der Capture-Geräte-Samplerate.
/// </summary>
public sealed class WasapiLoopbackSource : IAudioCapture
{
    private readonly ILogger<WasapiLoopbackSource> _log;
    private WasapiLoopbackCapture? _capture;
    private MMDevice? _device;
    private volatile bool _running;
    private long _lastFrameTicks;
    private static readonly TimeSpan SilenceThreshold = TimeSpan.FromMilliseconds(100);
    private System.Threading.Timer? _silenceTimer;
    private int _wasapiChannels = 2;

    public WasapiLoopbackSource(ILogger<WasapiLoopbackSource> log) => _log = log;

    public int SampleRate { get; private set; }
    /// <summary>Immer Stereo: Mehrkanalton wird vorher heruntergemischt.</summary>
    public int Channels => 2;
    public string? EndpointId { get; private set; }

    public event EventHandler? Interrupted;
    public event EventHandler<AudioFrameEventArgs>? Frame;
    public event EventHandler<AudioLevelEventArgs>? LevelChanged;
    private long _lastLevelEmitTicks;

    // Alle COM-Zugriffe laufen über den Threadpool (MTA). Würde der UI-Thread (STA) die Objekte anlegen,
    // scheiterte jeder spätere Zugriff von einem anderen Thread mit E_NOINTERFACE.
    public Task StartAsync(CaptureProfile profile, CancellationToken ct = default) => Task.Run(() => Start(profile), ct);

    private void Start(CaptureProfile profile)
    {
        StopInternal();

        var enumerator = new MMDeviceEnumerator();
        try
        {
            _device = ResolveDevice(enumerator, profile)
                      ?? throw new InvalidOperationException("Das Wiedergabegerät der Audio-Quelle ist nicht verfügbar.");

            _capture = new WasapiLoopbackCapture(_device);
            SampleRate = _capture.WaveFormat.SampleRate;
            _wasapiChannels = _capture.WaveFormat.Channels;
            EndpointId = _device.ID;

            _capture.DataAvailable += OnData;
            var started = _capture;
            _capture.RecordingStopped += (_, e) =>
            {
                if (e.Exception is null || !ReferenceEquals(started, _capture)) return;
                _log.LogError(e.Exception, "WASAPI-Loopback abgebrochen");
                EndpointId = null;
                Interrupted?.Invoke(this, EventArgs.Empty);
            };
            _capture.StartRecording();
            _running = true;
            _lastFrameTicks = DateTime.UtcNow.Ticks;
            // Windows liefert keine Blöcke, solange nichts spielt. Dann füllt der Timer mit Stille auf.
            _silenceTimer = new System.Threading.Timer(EmitSilenceIfStale, null, 50, 50);
            _log.LogInformation("Loopback gestartet auf '{Name}' ({Sr} Hz, {Ch} ch)", _device.FriendlyName, SampleRate, Channels);
        }
        catch
        {
            StopInternal();
            throw;
        }
        finally
        {
            enumerator.Dispose();
        }
    }

    private static MMDevice? ResolveDevice(MMDeviceEnumerator enumerator, CaptureProfile profile)
    {
        if (profile.FollowDefaultEndpoint || string.IsNullOrEmpty(profile.EndpointId))
        {
            try
            {
                return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            }
            catch
            {
                return null;
            }
        }

        foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            if (string.Equals(d.ID, profile.EndpointId, StringComparison.OrdinalIgnoreCase))
            {
                return d;
            }
            d.Dispose();
        }

        return null;
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        // Nach StopAsync können NAudio-Callbacks noch ein-, zweimal nachfeuern. Diese
        // Frames würden sonst LevelChanged-Events auslösen und die UI „weiterlaufen" lassen.
        if (!_running) return;
        if (e.BytesRecorded <= 0) return;

        // WASAPI-Loopback liefert IEEE float (32-bit). Wir mixen runter auf Stereo
        // und konvertieren zu 16-bit PCM. Ergibt immer Channels == 2 nach außen.
        var src = e.Buffer;
        var srcCh = Math.Max(1, _wasapiChannels);
        const int srcSampleSize = 4; // float32
        int frameCount = e.BytesRecorded / (srcSampleSize * srcCh);
        var pcm = new byte[frameCount * 2 * 2]; // Stereo, 16-bit

        const float DownmixGain = 0.707f; // -3 dB per ITU-R BS.775
        float peakL = 0f, peakR = 0f;

        for (int frame = 0; frame < frameCount; frame++)
        {
            int srcOffset = frame * srcSampleSize * srcCh;
            float l, r;

            switch (srcCh)
            {
                case 1:
                    // Mono → beide Kanäle gleich
                    l = r = BitConverter.ToSingle(src, srcOffset);
                    break;
                case 2:
                    l = BitConverter.ToSingle(src, srcOffset);
                    r = BitConverter.ToSingle(src, srcOffset + 4);
                    break;
                default:
                {
                    // 3+ Kanäle: WASAPI-Standard-Layout ist FL, FR, FC, LFE, BL, BR, SL, SR.
                    // Standard-Downmix: L = FL + 0.707·(FC + BL + SL), analog für R.
                    // LFE wird nicht eingemischt (Hochpass-relevant, klingt sonst dröhnig).
                    float fl = BitConverter.ToSingle(src, srcOffset + 0);
                    float fr = BitConverter.ToSingle(src, srcOffset + 4);
                    float fc = srcCh >= 3 ? BitConverter.ToSingle(src, srcOffset + 8) : 0f;
                    // [12..16] = LFE → ignorieren
                    float bl = srcCh >= 5 ? BitConverter.ToSingle(src, srcOffset + 16) : 0f;
                    float br = srcCh >= 6 ? BitConverter.ToSingle(src, srcOffset + 20) : 0f;
                    float sl = srcCh >= 7 ? BitConverter.ToSingle(src, srcOffset + 24) : 0f;
                    float sr = srcCh >= 8 ? BitConverter.ToSingle(src, srcOffset + 28) : 0f;
                    l = fl + DownmixGain * (fc + bl + sl);
                    r = fr + DownmixGain * (fc + br + sr);
                    break;
                }
            }

            l = Math.Clamp(l, -1.0f, 1.0f);
            r = Math.Clamp(r, -1.0f, 1.0f);

            var absL = MathF.Abs(l);
            var absR = MathF.Abs(r);
            if (absL > peakL) peakL = absL;
            if (absR > peakR) peakR = absR;

            short sl16 = (short)(l * short.MaxValue);
            short sr16 = (short)(r * short.MaxValue);
            int dst = frame * 4;
            pcm[dst + 0] = (byte)(sl16 & 0xFF);
            pcm[dst + 1] = (byte)((sl16 >> 8) & 0xFF);
            pcm[dst + 2] = (byte)(sr16 & 0xFF);
            pcm[dst + 3] = (byte)((sr16 >> 8) & 0xFF);
        }

        _lastFrameTicks = DateTime.UtcNow.Ticks;
        Frame?.Invoke(this, new AudioFrameEventArgs(pcm, pcm.Length));

        // Pegel-Event auf ~33 Hz drosseln.
        var nowTicks = DateTime.UtcNow.Ticks;
        if (nowTicks - _lastLevelEmitTicks > TimeSpan.TicksPerMillisecond * 30)
        {
            _lastLevelEmitTicks = nowTicks;
            LevelChanged?.Invoke(this, new AudioLevelEventArgs(peakL, peakR));
        }
    }

    private void EmitSilenceIfStale(object? state)
    {
        if (!_running) return;
        var now = DateTime.UtcNow.Ticks;
        var gap = TimeSpan.FromTicks(now - Volatile.Read(ref _lastFrameTicks));
        if (gap < SilenceThreshold) return;

        // Genau die vergangene Zeit auffüllen. Mit weniger liefe der Puffer der Empfänger allmählich leer.
        _lastFrameTicks = now;
        var frames = (int)(SampleRate * Math.Min(gap.TotalSeconds, 1));
        var pcm = new byte[frames * Channels * 2];
        Frame?.Invoke(this, new AudioFrameEventArgs(pcm, pcm.Length));
    }

    public Task StopAsync(CancellationToken ct = default)
        => Task.Run(StopInternal, ct);

    private void StopInternal()
    {
        // Zuerst _running auf false — damit der OnData-Frühausstieg greift, BEVOR
        // NAudios StopRecording die letzten Frames durch den Callback drückt.
        _running = false;

        try
        {
            _silenceTimer?.Dispose();
            _silenceTimer = null;
        }
        catch { /* ignore */ }

        try
        {
            _capture?.StopRecording();
        }
        catch
        {
            // ignore
        }

        var capture = _capture;
        _capture = null;
        capture?.Dispose();
        EndpointId = null;
        _device?.Dispose();
        _device = null;
    }

    public ValueTask DisposeAsync()
        => new(StopAsync());
}
