using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Infrastructure.Logging;
using wStreamAudio.Infrastructure.Streaming;
using wStreamAudio.Localization;

namespace wStreamAudio.Views.Settings;

/// <summary>Seite „Dienste": LMS, DLNA, AirPlay und der eigene Stream-Server.</summary>
public sealed partial class LmsServerPage : Page
{
    private readonly ISettingsService _settings;
    private readonly ILmsClient _lms;
    private readonly StreamPipelineCoordinator _pipeline;
    private readonly bool _loaded;

    public LmsServerPage(ISettingsService settings, ILmsClient lms, StreamPipelineCoordinator pipeline)
    {
        (_settings, _lms, _pipeline) = (settings, lms, pipeline);
        InitializeComponent();

        var s = settings.Current;
        SqueezeBoxToggle.IsOn = s.Services.SqueezeBox;
        HostBox.Text = s.Lms.Host;
        PortBox.Value = s.Lms.Port;
        DlnaToggle.IsOn = s.Services.Dlna;
        DlnaAutoToggle.IsOn = s.Services.DlnaAutoDiscover;
        DlnaBufferBox.Value = s.Services.DlnaBufferMs;
        AirPlayToggle.IsOn = s.Services.AirPlay;
        AirPlayAutoToggle.IsOn = s.Services.AirPlayAutoDiscover;
        StreamPortBox.Value = s.Streaming.HttpPort;
        FirewallToggle.IsOn = s.Streaming.SetFirewallRule;
        UpdateStreamUrl();
        _loaded = true;

        _pipeline.StreamingChanged += OnStreamingChanged;
        Unloaded += (_, _) => _pipeline.StreamingChanged -= OnStreamingChanged;
    }

    private void OnStreamingChanged(object? sender, bool e) => DispatcherQueue.TryEnqueue(UpdateStreamUrl);

    private void Save()
    {
        if (!_loaded) return;
        var s = _settings.Current;
        s.Services.SqueezeBox = SqueezeBoxToggle.IsOn;
        s.Lms.Host = HostBox.Text.Trim();
        s.Lms.Port = Read(PortBox, s.Lms.Port);
        s.Services.Dlna = DlnaToggle.IsOn;
        s.Services.DlnaAutoDiscover = DlnaAutoToggle.IsOn;
        s.Services.DlnaBufferMs = Read(DlnaBufferBox, s.Services.DlnaBufferMs);
        s.Services.AirPlay = AirPlayToggle.IsOn;
        s.Services.AirPlayAutoDiscover = AirPlayAutoToggle.IsOn;
        s.Streaming.HttpPort = Read(StreamPortBox, s.Streaming.HttpPort);
        s.Streaming.SetFirewallRule = FirewallToggle.IsOn;
        _settings.NotifyChanged();
    }

    /// <summary>Ein geleertes Zahlenfeld liefert NaN, dann gilt der bisherige Wert weiter.</summary>
    private static int Read(NumberBox box, int current) => double.IsNaN(box.Value) ? current : (int)box.Value;

    private void Setting_Changed(object sender, RoutedEventArgs e) => Save();
    private void Number_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args) => Save();

    private async void Service_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        Save();
        try { await _pipeline.ApplyDevicesAsync(); }
        catch (Exception ex) { AppLogger.Write(ex); }
    }

    private async void TestConnection_Click(object sender, RoutedEventArgs e)
    {
        TestButton.IsEnabled = false;
        ShowResult(InfoBarSeverity.Informational, Strings.SvcTesting);
        var result = await _lms.TestConnectionAsync(_settings.Current.Lms.Host, _settings.Current.Lms.Port);
        ShowResult(result.Status == LmsConnectionStatus.Connected ? InfoBarSeverity.Success : InfoBarSeverity.Error, result.Status switch
        {
            LmsConnectionStatus.Connected => Strings.LmsTestOk(result.Detail ?? string.Empty),
            LmsConnectionStatus.InvalidAddress => Strings.LmsTestInvalid,
            LmsConnectionStatus.Timeout => Strings.LmsTestTimeout,
            LmsConnectionStatus.Unreachable => Strings.LmsTestUnreachable(result.Detail ?? string.Empty),
            _ => Strings.LmsTestNotLms
        });
        TestButton.IsEnabled = true;
    }

    private void ShowResult(InfoBarSeverity severity, string message)
    {
        TestResultBar.Severity = severity;
        TestResultBar.Message = message;
        TestResultBar.IsOpen = true;
    }

    // ===== Stream-Server =====

    private void UpdateStreamUrl()
    {
        var url = _pipeline.StreamUrl?.ToString();
        StreamUrlBox.Text = url ?? Strings.SvcUrlInactive;
        OpenUrlButton.IsEnabled = TestUrlButton.IsEnabled = url is not null;
        StreamTestText.Text = string.Empty;
    }

    private void OpenStreamUrl_Click(object sender, RoutedEventArgs e)
    {
        if (_pipeline.StreamUrl is not { } url) return;
        try { Process.Start(new ProcessStartInfo(url.ToString()) { UseShellExecute = true }); }
        catch (Exception ex) { StreamTestText.Text = Strings.TestFailed(ex.Message); }
    }

    private async void TestStreamUrl_Click(object sender, RoutedEventArgs e)
    {
        if (_pipeline.StreamUrl is not { } url) return;
        TestUrlButton.IsEnabled = false;
        StreamTestText.Text = Strings.SvcTesting;
        try
        {
            using var http = new HttpClient();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await using var stream = await http.GetStreamAsync(url, limit.Token);
            var read = await stream.ReadAsync(new byte[256], limit.Token);
            StreamTestText.Text = read > 0 ? Strings.SvcTestOk : Strings.SvcTestEmpty;
        }
        catch (OperationCanceledException) { StreamTestText.Text = Strings.SvcTestEmpty; }
        catch (Exception ex) { StreamTestText.Text = Strings.TestFailed(ex.Message); }
        TestUrlButton.IsEnabled = _pipeline.IsStreaming;
    }
}
