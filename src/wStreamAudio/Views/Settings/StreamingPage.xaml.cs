using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Infrastructure.Logging;
using wStreamAudio.Infrastructure.Streaming;
using wStreamAudio.Localization;

namespace wStreamAudio.Views.Settings;

public sealed partial class StreamingPage : Page
{
    private readonly StreamPipelineCoordinator _pipeline;
    private readonly IAudioCapture _capture;
    private string? _startError;

    public StreamingPage(ISettingsService settings, StreamPipelineCoordinator pipeline, IAudioCapture capture, DeviceDiscovery discovery)
    {
        (_pipeline, _capture) = (pipeline, capture);
        InitializeComponent();
        UpdateState();

        var services = settings.Current.Services;
        foreach (var kind in Enum.GetValues<DeviceKind>().Where(services.IsOn))
        {
            var section = new DeviceSection(kind, settings, pipeline, discovery);
            Sections.Children.Add(section);
            var search = kind switch { DeviceKind.Lms => true, DeviceKind.Dlna => services.DlnaAutoDiscover, _ => services.AirPlayAutoDiscover };
            if (search) _ = section.SearchAsync();
        }
        if (Sections.Children.Count == 0)
            Sections.Children.Add(new TextBlock { Text = Strings.NothingEnabled, TextWrapping = TextWrapping.Wrap });

        _pipeline.StreamingChanged += OnStreamingChanged;
        _pipeline.SourceChanged += OnSourceChanged;
        _capture.LevelChanged += OnLevelChanged;
        Unloaded += (_, _) =>
        {
            _pipeline.StreamingChanged -= OnStreamingChanged;
            _pipeline.SourceChanged -= OnSourceChanged;
            _capture.LevelChanged -= OnLevelChanged;
        };
    }

    private void OnStreamingChanged(object? sender, bool e) => DispatcherQueue.TryEnqueue(() => { _startError = null; UpdateState(); });
    private void OnSourceChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(UpdateState);

    private void OnLevelChanged(object? sender, AudioLevelEventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_pipeline.IsStreaming) return;
        LevelLeftBar.Value = e.PeakLeft;
        LevelRightBar.Value = e.PeakRight;
    });

    private void UpdateState()
    {
        var streaming = _pipeline.IsStreaming;
        ShowToggle(streaming, streaming ? Strings.Pause : Strings.Play);
        LevelStatusText.Text = streaming ? Strings.LevelActive : Strings.LevelInactive;
        if (!streaming) LevelLeftBar.Value = LevelRightBar.Value = 0;

        var error = _startError ?? (_pipeline.SourceError is { } e ? Strings.SourceFailed(e) : null);
        ErrorBar.Message = error ?? string.Empty;
        ErrorBar.IsOpen = error is not null;
    }

    private void ShowToggle(bool playing, string text)
    {
        // Segoe Fluent Icons: Pause, Wiedergabe
        StreamToggleIcon.Glyph = playing ? "\uE769" : "\uE768";
        StreamToggleText.Text = text;
    }

    private async void StreamToggleButton_Click(object sender, RoutedEventArgs e)
    {
        StreamToggleButton.IsEnabled = false;
        var start = !_pipeline.IsStreaming;
        ShowToggle(start, start ? Strings.Starting : Strings.Stopping);
        _startError = null;
        try
        {
            if (start) await _pipeline.StartAsync();
            else await _pipeline.StopAsync();
        }
        catch (Exception ex)
        {
            AppLogger.Write(ex);
            _startError = Strings.PlaybackFailed(ex.Message);
        }
        StreamToggleButton.IsEnabled = true;
        UpdateState();
    }
}
