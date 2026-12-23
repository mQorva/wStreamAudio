using System.Diagnostics;
using System.Net;
using wStreamAudio.Core.Updates;
using wStreamAudio.Infrastructure.Logging;

namespace wStreamAudio.Infrastructure.Updates;

public enum UpdatePhase
{
    NotChecked, Checking, Downloading, Current, Ready, Installing,
    /// <summary>Der letzte Installationsversuch dieser Version blieb ohne Wirkung; sie lässt sich nur noch von Hand starten.</summary>
    InstallFailed,
    NotPublished, Unreachable, Rejected, Failed
}

public sealed record UpdateStatus(UpdatePhase Phase, string Version = "", int Percent = 0);

public sealed class AppUpdaterOptions
{
    public required string DataFolder { get; init; }
    public required Version InstalledVersion { get; init; }
    public required Func<UpdateSchedule> Schedule { get; init; }
    /// <summary>False, solange eine automatische Installation den Nutzer unterbrechen würde.</summary>
    public required Func<bool> IsIdle { get; init; }
    /// <summary>Beendet die App sauber; das Setup wartet auf das Prozessende.</summary>
    public required Func<Task> Exit { get; init; }
    public string AppFolder { get; init; } = AppContext.BaseDirectory;
    public Func<DateTime> Now { get; init; } = () => DateTime.Now;
    public HttpMessageHandler? Http { get; init; }
    public string? PublicKey { get; init; }
    public Action<ProcessStartInfo>? StartInstaller { get; init; }
}

/// <summary>
/// Prüft alle sechs Stunden den signierten Update-Feed, lädt neue Versionen im Hintergrund und startet deren Setup.
/// Alle Aufrufe kommen vom UI-Thread; <see cref="Changed"/> wird auch dort ausgelöst.
/// </summary>
public sealed class AppUpdater
{
    /// <summary>Nur für die lokale Abnahme: Feed von diesem Rechner; Signatur und Prüfsumme gelten unverändert.</summary>
    private const string OriginOverrideVariable = "MQ_DESKTOP_UPDATE_ORIGIN";
    private const string PublicKeyResource = "Updates.release-public-key.pem";
    private const int BufferBytes = 65536;
    private static readonly Uri DefaultOrigin = new("https://www.mqorva.de");
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(15);

    private readonly AppUpdaterOptions _options;
    private readonly HttpClient _http;
    private readonly Uri _origin = ResolveOrigin();
    private readonly string _folder;
    private readonly CancellationTokenSource _stop = new();
    private bool _busy;
    private DateTime? _lastCheck;
    private DateOnly? _scheduledDay;
    private UpdateSchedule? _dueFor;
    private UpdateRelease? _release;
    private string? _installer;

    public AppUpdater(AppUpdaterOptions options)
    {
        _options = options;
        _folder = Path.Combine(options.DataFolder, "Updates");
        _http = new HttpClient(options.Http ?? new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>Nur mit dem Setup installierte Fassungen lassen sich aktualisieren, nicht Entwicklungs-Builds.</summary>
    public bool IsInstalled => File.Exists(Path.Combine(_options.AppFolder, "unins000.exe"));
    public string InstalledVersion => _options.InstalledVersion.ToString(3);
    public UpdateStatus Status { get; private set; } = new(UpdatePhase.NotChecked);
    public bool IsBusy => _busy;
    public bool IsReady => !_busy && _installer is not null;
    public event EventHandler? Changed;

    private string AttemptFile => Path.Combine(_folder, "attempt.txt");

    /// <summary>Regelmäßiger Aufruf, etwa alle 30 Sekunden; <paramref name="first"/> genau einmal beim Programmstart.</summary>
    public async Task TickAsync(bool first = false)
    {
        if (!IsInstalled || _busy || _stop.IsCancellationRequested) return;
        var now = _options.Now();
        var schedule = _options.Schedule();
        var scheduled = schedule.Mode == UpdateInstallMode.Time && _scheduledDay != DateOnly.FromDateTime(now) &&
            now.Hour == schedule.Time.Hours && now.Minute == schedule.Time.Minutes;
        if (scheduled) _scheduledDay = DateOnly.FromDateTime(now);
        if (scheduled || (first && schedule.Mode == UpdateInstallMode.Start)) _dueFor = schedule;

        if (first || scheduled || _lastCheck is null || now - _lastCheck >= CheckInterval || now < _lastCheck) await CheckAsync();
        else UpdateRelease.CleanupCache(_folder, _options.InstalledVersion);

        if (_dueFor is null) return;
        // Zwischenzeitlich geänderte Einstellungen und fehlgeschlagene Versuche heben die Automatik auf.
        if (!IsReady || Status.Phase == UpdatePhase.InstallFailed || _dueFor != _options.Schedule()) _dueFor = null;
        else if (_options.IsIdle()) await InstallAsync(automatic: true);
    }

    public Task CheckAsync() => RunAsync(async ct =>
    {
        _release = null;
        _installer = null;
        _lastCheck = _options.Now();
        Notify(new(UpdatePhase.Checking));
        var installed = _options.InstalledVersion;
        var release = await FetchReleaseAsync(ct);
        var latest = Version.Parse(release.Version);
        UpdateRelease.CleanupCache(_folder, installed, latest);
        if (latest <= installed)
        {
            if (File.Exists(AttemptFile)) File.Delete(AttemptFile);
            Notify(new(UpdatePhase.Current));
            return;
        }

        var file = await DownloadAsync(release, ct);
        _release = release;
        _installer = file;
        var failedBefore = File.Exists(AttemptFile) && await File.ReadAllTextAsync(AttemptFile, ct) == release.Version;
        Notify(new(failedBefore ? UpdatePhase.InstallFailed : UpdatePhase.Ready, release.Version));
    });

    public Task InstallAsync(bool automatic = false) => RunAsync(async ct =>
    {
        if (_release is not { } release || _installer is not { } installer) return;
        var previous = Status;
        Notify(new(UpdatePhase.Installing, release.Version));
        // Zurückgezogene oder ersetzte Versionen nicht mehr installieren.
        if (await FetchReleaseAsync(ct) != release || !await UpdateRelease.MatchesAsync(installer, release, ct))
        {
            _installer = null;
            throw new InvalidDataException("Update nicht mehr verfügbar.");
        }
        if (automatic && !_options.IsIdle())
        {
            Notify(previous); // Der nächste Takt versucht es erneut.
            return;
        }

        _dueFor = null;
        await File.WriteAllTextAsync(AttemptFile, release.Version, ct);
        var start = new ProcessStartInfo(installer) { UseShellExecute = false };
        // Bei Installation von Hand zeigt das Setup seinen Fortschritt; automatisch bleibt es unsichtbar.
        foreach (var argument in new[] { automatic ? "/VERYSILENT" : "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/NOCLOSEAPPLICATIONS", "/SP-",
            "/UPDATE=1", $"/UPDATEPID={Environment.ProcessId}", $"/DIR={Path.TrimEndingDirectorySeparator(_options.AppFolder)}",
            $"/LOG={Path.Combine(_folder, "install.log")}" }) start.ArgumentList.Add(argument);
        if (_options.StartInstaller is { } launch) launch(start);
        else using (Process.Start(start) ?? throw new InvalidOperationException("Das Setup konnte nicht gestartet werden.")) { }
        _stop.Cancel();
        await _options.Exit();
    });

    public void Stop() => _stop.Cancel();

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (!IsInstalled || _busy || _stop.IsCancellationRequested) return;
        _busy = true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(DownloadTimeout);
        try { await action(timeout.Token); }
        catch (Exception) when (_stop.IsCancellationRequested) { /* Die App wird beendet. */ }
        catch (Exception ex)
        {
            AppLogger.Write(ex);
            Status = new(ex switch
            {
                HttpRequestException { StatusCode: HttpStatusCode.NotFound } => UpdatePhase.NotPublished,
                HttpRequestException or OperationCanceledException or HttpIOException => UpdatePhase.Unreachable,
                InvalidDataException => UpdatePhase.Rejected,
                _ => UpdatePhase.Failed
            });
            _installer = null;
        }
        finally
        {
            _busy = false;
            if (!_stop.IsCancellationRequested) Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task<UpdateRelease> FetchReleaseAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(MetadataTimeout);
        using var response = await _http.GetAsync(new Uri(_origin, UpdateRelease.FeedPath), HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        EnsureSuccess(response);
        await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var buffer = new MemoryStream();
        await CopyAsync(source, buffer, UpdateRelease.MaxMetadataBytes, null, timeout.Token);
        return UpdateRelease.Verify(buffer.ToArray(), _options.PublicKey ?? await ReadPublicKeyAsync());
    }

    private async Task<string> DownloadAsync(UpdateRelease release, CancellationToken ct)
    {
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, UpdateRelease.InstallerName(release.Version));
        if (await UpdateRelease.MatchesAsync(file, release, ct)) return file;
        Notify(new(UpdatePhase.Downloading, release.Version));
        var part = file + ".part";
        try
        {
            using var response = await _http.GetAsync(new Uri(_origin, release.Path), HttpCompletionOption.ResponseHeadersRead, ct);
            EnsureSuccess(response);
            await using (var source = await response.Content.ReadAsStreamAsync(ct))
            await using (var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, BufferBytes, useAsync: true))
            {
                await CopyAsync(source, target, release.Size, total =>
                {
                    var percent = (int)(total * 100 / release.Size);
                    if (percent != Status.Percent) Notify(new(UpdatePhase.Downloading, release.Version, percent));
                }, ct);
            }
            if (!await UpdateRelease.MatchesAsync(part, release, ct)) throw new InvalidDataException("Die Update-Datei ist beschädigt.");
            File.Move(part, file, overwrite: true);
            return file;
        }
        finally { File.Delete(part); }
    }

    private static async Task CopyAsync(Stream source, Stream target, long limit, Action<long>? progress, CancellationToken ct)
    {
        var buffer = new byte[BufferBytes];
        long total = 0;
        int count;
        while ((count = await source.ReadAsync(buffer, ct)) > 0)
        {
            total += count;
            if (total > limit) throw new InvalidDataException("Ungültige Dateigröße.");
            await target.WriteAsync(buffer.AsMemory(0, count), ct);
            progress?.Invoke(total);
        }
    }

    /// <summary>Weiterleitungen gelten als Fehler: Der Feed und die Versionsdateien liegen unter festen Adressen.</summary>
    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException($"HTTP {(int)response.StatusCode}", null, response.StatusCode);
    }

    private static async Task<string> ReadPublicKeyAsync()
    {
        await using var stream = typeof(AppUpdater).Assembly.GetManifestResourceStream(PublicKeyResource)
            ?? throw new InvalidOperationException("Prüfschlüssel fehlt.");
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    private static Uri ResolveOrigin() =>
        Uri.TryCreate(Environment.GetEnvironmentVariable(OriginOverrideVariable), UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttp && uri.Host is "127.0.0.1" or "localhost" ? uri : DefaultOrigin;

    private void Notify(UpdateStatus status)
    {
        Status = status;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
