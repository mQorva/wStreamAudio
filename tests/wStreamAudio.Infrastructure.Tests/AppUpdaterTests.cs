using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using wStreamAudio.Core.Updates;
using wStreamAudio.Infrastructure.Updates;
using Xunit;

namespace wStreamAudio.Infrastructure.Tests;

public sealed class AppUpdaterTests : IDisposable
{
    private const string Product = UpdateRelease.ProductId;
    private static readonly byte[] Setup = "MZ-Testsetup"u8.ToArray();
    private readonly RSA _key = RSA.Create(2048);
    private readonly string _root = Directory.CreateTempSubdirectory("AppUpdater-").FullName;
    private readonly List<ProcessStartInfo> _started = [];
    private UpdateSchedule _schedule = new(UpdateInstallMode.Start, UpdateSchedule.DefaultTime);
    private DateTime _now = new(2026, 12, 23, 12, 0, 0);
    private bool _idle = true;
    private int _exits;
    private UpdateRelease _offered = Release("2.0.0");
    private byte[] _download = Setup;

    public AppUpdaterTests() => File.WriteAllText(Path.Combine(_root, "unins000.exe"), "");

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static UpdateRelease Release(string version) => new(1, Product, version, "windows", "x64",
        $"/downloads/{Product}/windows/x64/{version}/{Product}-{version}.exe", Setup.Length, Convert.ToHexString(SHA256.HashData(Setup)).ToLowerInvariant());

    private static byte[] Sign(UpdateRelease release, RSA key)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(release, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            payload = Convert.ToBase64String(payload),
            signature = Convert.ToBase64String(key.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
        });
    }

    private AppUpdater Updater(string installed = "1.0.0", Func<Uri, HttpResponseMessage>? respond = null) => new(new AppUpdaterOptions
    {
        DataFolder = _root, AppFolder = _root, InstalledVersion = Version.Parse(installed),
        Schedule = () => _schedule, IsIdle = () => _idle, Now = () => _now,
        Exit = () => { _exits++; return Task.CompletedTask; },
        PublicKey = _key.ExportSubjectPublicKeyInfoPem(), StartInstaller = _started.Add,
        Http = new FeedHandler(respond ?? (uri => new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(uri.AbsolutePath == UpdateRelease.FeedPath ? Sign(_offered, _key) : _download)
        }))
    });

    private sealed class FeedHandler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request.RequestUri!));
    }

    [Fact]
    public void Only_the_pinned_key_and_matching_metadata_authorize_an_update()
    {
        using var other = RSA.Create(2048);
        var pem = _key.ExportSubjectPublicKeyInfoPem();
        Assert.Equal(_offered, UpdateRelease.Verify(Sign(_offered, _key), pem));
        Assert.Throws<InvalidDataException>(() => UpdateRelease.Verify(Sign(_offered, other), pem));
        Assert.Throws<InvalidDataException>(() => UpdateRelease.Verify("<html>"u8.ToArray(), pem));
        foreach (var release in new[] { _offered with { Product = "m1connect" }, _offered with { Path = "/downloads/../evil.exe" },
            _offered with { Version = "02.0.0" }, _offered with { Version = "2.0.0.0" }, _offered with { Size = 0 } })
            Assert.Throws<InvalidDataException>(() => UpdateRelease.Verify(Sign(release, _key), pem));
    }

    [Fact]
    public async Task Start_mode_installs_on_the_first_tick_and_closes_the_app()
    {
        await Updater().TickAsync(first: true);
        var start = Assert.Single(_started);
        Assert.Contains("/VERYSILENT", start.ArgumentList);
        Assert.Contains($"/UPDATEPID={Environment.ProcessId}", start.ArgumentList);
        Assert.Equal(Setup, File.ReadAllBytes(start.FileName));
        Assert.Equal(1, _exits);
    }

    [Fact]
    public async Task Manual_mode_only_offers_the_update_until_the_user_installs_it()
    {
        _schedule = _schedule with { Mode = UpdateInstallMode.Manual };
        var updater = Updater();
        await updater.TickAsync(first: true);
        Assert.Equal(new UpdateStatus(UpdatePhase.Ready, "2.0.0"), updater.Status);
        Assert.Empty(_started);
        await updater.InstallAsync();
        Assert.Contains("/SILENT", Assert.Single(_started).ArgumentList);
    }

    [Fact]
    public async Task Automatic_installation_waits_until_the_app_is_idle()
    {
        _idle = false;
        var updater = Updater();
        await updater.TickAsync(first: true);
        await updater.TickAsync();
        Assert.Empty(_started);
        _idle = true;
        await updater.TickAsync();
        Assert.Single(_started);
    }

    [Fact]
    public async Task Switching_to_manual_cancels_a_waiting_installation()
    {
        _idle = false;
        var updater = Updater();
        await updater.TickAsync(first: true);
        _schedule = _schedule with { Mode = UpdateInstallMode.Manual };
        _idle = true;
        await updater.TickAsync();
        Assert.Empty(_started);
        Assert.True(updater.IsReady);
    }

    [Fact]
    public async Task Time_mode_installs_only_at_the_chosen_time()
    {
        _schedule = new(UpdateInstallMode.Time, TimeSpan.FromHours(3));
        var updater = Updater();
        await updater.TickAsync(first: true);
        Assert.Empty(_started);
        _now = _now.Date.AddDays(1).AddHours(3);
        await updater.TickAsync();
        Assert.Single(_started);
    }

    [Fact]
    public async Task A_setup_without_effect_is_not_repeated_automatically()
    {
        await Updater().TickAsync(first: true);
        var restarted = Updater();
        await restarted.TickAsync(first: true);
        Assert.Single(_started);
        Assert.Equal(UpdatePhase.InstallFailed, restarted.Status.Phase);
        Assert.True(restarted.IsReady);

        _offered = Release("2.0.1");
        await Updater().TickAsync(first: true);
        Assert.Equal(2, _started.Count);
    }

    [Fact]
    public async Task Damaged_downloads_are_rejected_and_removed()
    {
        _download = Setup.Reverse().ToArray();
        var updater = Updater();
        await updater.TickAsync(first: true);
        Assert.Equal(UpdatePhase.Rejected, updater.Status.Phase);
        Assert.False(updater.IsReady);
        Assert.Empty(_started);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "Updates")));
    }

    [Fact]
    public async Task A_withdrawn_release_is_not_installed()
    {
        _schedule = _schedule with { Mode = UpdateInstallMode.Manual };
        var updater = Updater();
        await updater.CheckAsync();
        _offered = Release("1.0.0");
        await updater.InstallAsync();
        Assert.Empty(_started);
        Assert.Equal(UpdatePhase.Rejected, updater.Status.Phase);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, UpdatePhase.NotPublished)]
    [InlineData(HttpStatusCode.Found, UpdatePhase.Unreachable)]
    [InlineData(HttpStatusCode.BadGateway, UpdatePhase.Unreachable)]
    public async Task Server_answers_are_reported(HttpStatusCode code, UpdatePhase expected)
    {
        var updater = Updater(respond: _ => new(code));
        await updater.CheckAsync();
        Assert.Equal(expected, updater.Status.Phase);
    }

    [Fact]
    public async Task Installed_version_is_current_and_old_downloads_are_removed()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "Updates")).FullName;
        foreach (var name in new[] { $"{Product}-2.0.0.exe", $"{Product}-1.9.0.exe", "install.log" }) File.WriteAllText(Path.Combine(folder, name), "");
        var updater = Updater(installed: "2.0.0");
        await updater.CheckAsync();
        Assert.Equal(UpdatePhase.Current, updater.Status.Phase);
        Assert.Equal(["install.log"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_fresh_installation_without_an_update_folder_is_current()
    {
        var updater = Updater(installed: "2.0.0");
        await updater.CheckAsync();
        Assert.Equal(UpdatePhase.Current, updater.Status.Phase);
    }

    [Fact]
    public async Task Development_builds_never_update()
    {
        File.Delete(Path.Combine(_root, "unins000.exe"));
        var updater = Updater(respond: _ => throw new InvalidOperationException("Kein Abruf erwartet."));
        await updater.TickAsync(first: true);
        Assert.Equal(UpdatePhase.NotChecked, updater.Status.Phase);
    }

    [Fact]
    public void The_shipped_key_matches_the_release_signing_key_format()
    {
        using var stream = typeof(AppUpdater).Assembly.GetManifestResourceStream("Updates.release-public-key.pem")!;
        using var rsa = RSA.Create();
        rsa.ImportFromPem(new StreamReader(stream).ReadToEnd());
        Assert.True(rsa.KeySize >= 2048);
    }
}
