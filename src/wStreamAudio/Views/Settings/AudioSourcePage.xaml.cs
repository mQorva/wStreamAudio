using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Infrastructure.Streaming;
using wStreamAudio.Localization;

namespace wStreamAudio.Views.Settings;

public sealed partial class AudioSourcePage : Page
{
    private readonly ISettingsService _settings;
    private readonly IAudioEndpointCatalog _catalog;
    private readonly StreamPipelineCoordinator _pipeline;

    public AudioSourcePage(ISettingsService settings, IAudioEndpointCatalog catalog, StreamPipelineCoordinator pipeline)
    {
        (_settings, _catalog, _pipeline) = (settings, catalog, pipeline);
        InitializeComponent();
        Refresh();
        // Quellen lassen sich auch im Tray wechseln, Geräte jederzeit an- und abstecken.
        _pipeline.SourceChanged += OnChanged;
        _catalog.EndpointsChanged += OnChanged;
        Unloaded += (_, _) =>
        {
            _pipeline.SourceChanged -= OnChanged;
            _catalog.EndpointsChanged -= OnChanged;
        };
    }

    private void OnChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() => Refresh());

    private CaptureProfile? Selected => (SourceList.SelectedItem as AudioSourceItem)?.Profile;

    private void Refresh(CaptureProfile? select = null)
    {
        var active = _settings.Current.ActiveCaptureProfile();
        var devices = _catalog.EnumerateRenderEndpoints();
        var standard = devices.FirstOrDefault(d => d.IsDefault)?.DisplayName ?? Strings.SrcUnavailable;
        var items = _settings.Current.CaptureProfiles.Select(p => new AudioSourceItem(
            p,
            string.IsNullOrEmpty(p.Name) ? Strings.SrcDefaultName : p.Name,
            p.FollowDefaultEndpoint ? Strings.SrcFollows(standard)
                : devices.FirstOrDefault(d => d.Id == p.EndpointId)?.DisplayName ?? $"{p.EndpointDisplayName} ({Strings.SrcUnavailable})",
            p == active)).ToList();
        select ??= Selected;
        SourceList.ItemsSource = items;
        SourceList.SelectedItem = items.FirstOrDefault(i => i.Profile == select) ?? items.First(i => i.IsActive);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var item = SourceList.SelectedItem as AudioSourceItem;
        EditButton.IsEnabled = item is not null;
        UseButton.IsEnabled = item is { IsActive: false };
        DeleteButton.IsEnabled = item is not null && _settings.Current.CaptureProfiles.Count > 1;
    }

    private void SourceList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async void Use_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } p) await _pipeline.SelectSourceAsync(p.Id);
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var profile = new CaptureProfile { FollowDefaultEndpoint = false, EndpointId = _catalog.GetDefaultRenderEndpoint()?.Id };
        if (!await EditAsync(profile)) return;
        _settings.Current.CaptureProfiles.Add(profile);
        _settings.NotifyChanged();
        Refresh(profile);
    }

    private async void Edit_Click(object sender, RoutedEventArgs e) => await EditSelectedAsync();
    private async void SourceList_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e) => await EditSelectedAsync();

    private async Task EditSelectedAsync()
    {
        if (Selected is not { } profile || !await EditAsync(profile)) return;
        _settings.NotifyChanged();
        Refresh(profile);
        await _pipeline.ApplySourceAsync();
    }

    private async Task<bool> EditAsync(CaptureProfile profile)
        => await new CaptureProfileEditDialog(profile, _catalog) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme }.ShowAsync() == ContentDialogResult.Primary;

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } profile) return;
        _settings.Current.CaptureProfiles.Remove(profile);
        await _pipeline.SelectSourceAsync(_settings.Current.ActiveCaptureProfile().Id);
    }
}

public sealed record AudioSourceItem(CaptureProfile Profile, string Name, string Detail, bool IsActive);
