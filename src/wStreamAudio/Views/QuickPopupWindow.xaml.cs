using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Core.Settings;
using wStreamAudio.Infrastructure.Logging;
using wStreamAudio.Infrastructure.Streaming;
using wStreamAudio.Localization;
using wStreamAudio.Services;
using wStreamAudio.ViewModels;

namespace wStreamAudio.Views;

/// <summary>Mini-Fenster ohne Rahmen. Breite fest, Höhe nach Inhalt, die Position wird gespeichert.</summary>
public sealed partial class QuickPopupWindow : Window
{
    private const int LogicalWidth = 380;
    private const int TitleHeight = 36;
    private const int EdgeMargin = 12;

    private readonly ISettingsService _settings;
    private readonly StreamPipelineCoordinator _pipeline;
    private readonly DeviceDiscovery _discovery;
    private readonly OverlappedPresenter _presenter;
    private readonly DeviceItemList _devices;
    private string? _startError;
    private double _scale;
    private bool _placed;
    /// <summary>Noch am Standardplatz unten rechts, mit Abstand zum Rand.</summary>
    private bool _docked;

    public QuickPopupWindow(ISettingsService settings, StreamPipelineCoordinator pipeline, DeviceDiscovery discovery)
    {
        (_settings, _pipeline, _discovery) = (settings, pipeline, discovery);
        InitializeComponent();
        Title = "wStreamAudio";

        _presenter = OverlappedPresenter.Create();
        _presenter.IsResizable = false;
        _presenter.IsMaximizable = false;
        _presenter.IsMinimizable = false;
        _presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
        AppWindow.SetPresenter(_presenter);
        AppWindow.IsShownInSwitchers = false;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);

        // Mica statt Acrylic: Acrylic wechselt beim Aktivieren sichtbar die Farbe.
        SystemBackdrop = new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.Base };
        ThemeService.ApplyTo(this, _settings.Current.General.Theme);

        _devices = new DeviceItemList(settings, pipeline, discovery, DispatcherQueue, VisibleDevices);
        DeviceList.ItemsSource = _devices.Items;
        _devices.Items.CollectionChanged += (_, _) => UpdateState();

        _pipeline.StreamingChanged += OnStreamingChanged;
        _pipeline.SourceChanged += OnSourceChanged;
        Strings.LanguageChanged += OnLanguageChanged;
        AppWindow.Changed += OnAppWindowChanged;
        Closed += OnClosed;
        UpdateState();
    }

    private IEnumerable<IDeviceEntry> VisibleDevices()
    {
        var s = _settings.Current;
        return Enum.GetValues<DeviceKind>().Where(s.Services.IsOn).SelectMany(s.Devices).Where(d => d.IsEnabled);
    }

    // ===== Anzeige =====

    private void UpdateState()
    {
        ShowPlayState(_pipeline.IsStreaming, _pipeline.IsStreaming ? Strings.Pause : Strings.Play);

        var error = _startError ?? (_pipeline.SourceError is { } e ? Strings.SourceFailed(e) : null);
        MessageText.Text = error ?? Strings.MiniEmpty;
        MessageText.Visibility = error is not null || _devices.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Segoe Fluent Icons: Pin gesetzt, Pin lösen
        var pinned = _settings.Current.QuickPopupSticky;
        _presenter.IsAlwaysOnTop = pinned;
        PinIcon.Glyph = pinned ? "\uE718" : "\uE77A";
        PinIcon.Opacity = pinned ? 1 : 0.7;
        var tip = pinned ? Strings.MiniUnpin : Strings.MiniPin;
        ToolTipService.SetToolTip(PinButton, tip);
        AutomationProperties.SetName(PinButton, tip);
    }

    private void ShowPlayState(bool playing, string text)
    {
        PlayPauseIcon.Glyph = playing ? "\uE769" : "\uE768";
        PlayPauseText.Text = text;
    }

    private void OnStreamingChanged(object? sender, bool e) => DispatcherQueue.TryEnqueue(() => { _startError = null; UpdateState(); });
    private void OnSourceChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(UpdateState);
    private void OnLanguageChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        Bindings.Update();
        _devices.Update();
        UpdateState();
    });

    // ===== Bedienung =====

    private async void PlayPauseButton_Click(object sender, RoutedEventArgs e) => await TogglePlaybackAsync();

    private async void PlayPauseText_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        e.Handled = true;
        await TogglePlaybackAsync();
    }

    private async Task TogglePlaybackAsync()
    {
        if (!PlayPauseButton.IsEnabled) return;
        PlayPauseButton.IsEnabled = false;
        var start = !_pipeline.IsStreaming;
        ShowPlayState(start, start ? Strings.Starting : Strings.Stopping);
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
        PlayPauseButton.IsEnabled = true;
        UpdateState();
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.QuickPopupSticky = !_settings.Current.QuickPopupSticky;
        _settings.NotifyChanged();
        UpdateState();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => App.Instance?.HideQuickPopup();
    private void OpenSettings_Click(object sender, RoutedEventArgs e) => App.Instance?.ShowSettingsWindow();

    private void DragRegion_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        App.Instance?.ShowSettingsWindow();
        e.Handled = true;
    }

    // ===== Größe und Position =====

    public void ShowAtTray()
    {
        if (!_placed)
        {
            var saved = _settings.Current.QuickPopupPlacement;
            if (saved?.X is int x && saved.Y is int y && DisplayArea.GetFromPoint(new PointInt32(x, y), DisplayAreaFallback.None) is not null)
            {
                AppWindow.Move(new PointInt32(x, y));
            }
            else
            {
                // Unten rechts. FitToContent schiebt das Fenster von hier in den sichtbaren Bereich.
                _docked = true;
                var area = DisplayArea.Primary.WorkArea;
                AppWindow.Move(new PointInt32(area.X + area.Width - 1, area.Y + area.Height - 1));
            }
            _placed = true;
        }
        UpdateState();
        _devices.Update();
        FitToContent();
        AppWindow.Show();

        _settings.Current.QuickPopupOpen = true;
        _settings.NotifyChanged();
        App.Instance?.NotifyQuickPopupVisibilityChanged();
        if (_settings.Current.Services.SqueezeBox) _ = RefreshPlayersAsync();
    }

    private async Task RefreshPlayersAsync()
    {
        try { await _discovery.RefreshAsync(DeviceKind.Lms); }
        catch (Exception ex) { AppLogger.Write(ex); }
    }

    private void ContentPanel_SizeChanged(object sender, SizeChangedEventArgs e) => DispatcherQueue.TryEnqueue(FitToContent);

    private void FitToContent()
    {
        if (!_placed) return;
        try
        {
            _scale = AppInfo.ScaleOf(this);
            var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
            var margin = _docked ? (int)(EdgeMargin * _scale) : 0;
            var width = (int)(LogicalWidth * _scale);
            var content = ContentPanel.ActualHeight > 0 ? ContentPanel.ActualHeight : 100;
            var height = Math.Min((int)Math.Ceiling((TitleHeight + content) * _scale), work.Height - 2 * margin);

            var x = Math.Clamp(AppWindow.Position.X, work.X, Math.Max(work.X, work.X + work.Width - width - margin));
            var y = Math.Clamp(AppWindow.Position.Y, work.Y, Math.Max(work.Y, work.Y + work.Height - height - margin));
            var target = new RectInt32(x, y, width, height);
            if (AppWindow.Position.X == x && AppWindow.Position.Y == y && AppWindow.Size.Width == width && AppWindow.Size.Height == height) return;
            AppWindow.MoveAndResize(target);
        }
        catch (Exception ex) { AppLogger.Write(ex); }
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!_placed || !args.DidPositionChange) return;
        _settings.Current.QuickPopupPlacement = new WindowPlacement { X = sender.Position.X, Y = sender.Position.Y };
        _settings.NotifyChanged();
        // Auf einem Monitor mit anderer Skalierung braucht das Fenster eine neue Größe.
        if (_scale > 0 && Math.Abs(AppInfo.ScaleOf(this) - _scale) > 0.01) DispatcherQueue.TryEnqueue(FitToContent);
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _pipeline.StreamingChanged -= OnStreamingChanged;
        _pipeline.SourceChanged -= OnSourceChanged;
        Strings.LanguageChanged -= OnLanguageChanged;
        AppWindow.Changed -= OnAppWindowChanged;
        _devices.Dispose();
    }
}
