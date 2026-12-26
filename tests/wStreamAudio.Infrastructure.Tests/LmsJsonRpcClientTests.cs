using System.Net;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Settings;
using wStreamAudio.Infrastructure.Audio;
using wStreamAudio.Infrastructure.Firewall;
using wStreamAudio.Infrastructure.Lms;
using Xunit;

namespace wStreamAudio.Infrastructure.Tests;

public sealed class LmsJsonRpcClientTests
{
    private sealed class Handler(string answer) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add($"{request.RequestUri} {await request.Content!.ReadAsStringAsync(ct)}");
            return new(HttpStatusCode.OK) { Content = new StringContent(answer) };
        }
    }

    private sealed class Settings : ISettingsService
    {
        public SettingsModel Current { get; } = new();
        public Task<SettingsModel> LoadAsync(CancellationToken ct) => Task.FromResult(Current);
        public Task SaveAsync(CancellationToken ct) => Task.CompletedTask;
        public void NotifyChanged() { }
#pragma warning disable CS0067
        public event EventHandler? Saved;
#pragma warning restore CS0067
    }

    [Fact]
    public async Task New_address_applies_to_the_next_request()
    {
        var (handler, settings) = (new Handler("{}"), new Settings());
        var sut = new LmsJsonRpcClient(new HttpClient(handler), settings);
        settings.Current.Lms.Host = "eins";
        await sut.StopAsync("a");
        settings.Current.Lms.Host = "http://zwei:1234/";
        await sut.SyncAsync("leiter", "neu");
        Assert.StartsWith("http://eins:9000/jsonrpc.js ", handler.Requests[0]);
        Assert.StartsWith("http://zwei:9000/jsonrpc.js ", handler.Requests[1]);
        Assert.Contains("""["leiter",["sync","neu"]]""", handler.Requests[1]);
    }

    [Theory]
    [InlineData("""{"result":{"_version":"9.0.3"}}""", LmsConnectionStatus.Connected)]
    [InlineData("{}", LmsConnectionStatus.NotAnLms)]
    [InlineData("<html>", LmsConnectionStatus.NotAnLms)]
    public async Task Connection_test_recognises_an_lms(string answer, LmsConnectionStatus expected)
        => Assert.Equal(expected, (await new LmsJsonRpcClient(new HttpClient(new Handler(answer)), new Settings()).TestConnectionAsync("lms", 9000)).Status);

    [Theory]
    [InlineData(8721, true)]
    [InlineData(872, false)]
    [InlineData(9000, false)]
    public void Firewall_rule_counts_only_for_its_port(int port, bool expected)
        => Assert.Equal(expected, NetshFirewallService.ListsPort("Regelname:   wStreamAudio\r\nLokaler Port:   8721\r\nRemoteport:   Beliebig\r\n", port));

    [Fact]
    public void Resampler_keeps_length_and_level_across_blocks()
    {
        var (sut, total) = (new LinearResampler(), 0);
        var block = new byte[479 * 4];
        for (var i = 0; i < block.Length; i += 2) BitConverter.TryWriteBytes(block.AsSpan(i), (short)1000);
        for (var i = 0; i < 100; i++)
        {
            var output = sut.Process(block, 48000, 44100);
            total += output.Length / 4;
            for (var s = 0; s < output.Length; s += 2) Assert.Equal(1000, BitConverter.ToInt16(output, s));
        }
        Assert.InRange(total, 47900 * 441 / 480 - 2, 47900 * 441 / 480 + 2);
    }
}
