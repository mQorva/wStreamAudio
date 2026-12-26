using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Infrastructure.Logging;
using wStreamAudio.Infrastructure.Streaming;
using wStreamAudio.Localization;
using wStreamAudio.ViewModels;

namespace wStreamAudio.Views.Settings;

/// <summary>Geräte eines Dienstes: Suche, Reihenfolge, Lautstärke und Auswahl.</summary>
public sealed partial class DeviceSection : UserControl
{
    private readonly DeviceKind _kind;
    private readonly ISettingsService _settings;
    private readonly StreamPipelineCoordinator _pipeline;
    private readonly DeviceDiscovery _discovery;
    private readonly DeviceItemList _devices;
    private readonly string _description;

    public DeviceSection(DeviceKind kind, ISettingsService settings, StreamPipelineCoordinator pipeline, DeviceDiscovery discovery)
    {
        (_kind, _settings, _pipeline, _discovery) = (kind, settings, pipeline, discovery);
        InitializeComponent();
        (HeaderText.Text, _description) = kind switch
        {
            DeviceKind.Lms => (Strings.LmsHeader, Strings.LmsDesc),
            DeviceKind.Dlna => (Strings.DlnaHeader, Strings.DlnaDesc),
            _ => (Strings.AirPlayHeader, Strings.AirPlayDesc)
        };
        HintText.Text = _description;
        _devices = new DeviceItemList(settings, pipeline, discovery, DispatcherQueue, () => settings.Current.Devices(kind));
        DeviceList.ItemsSource = _devices.Items;
        Unloaded += (_, _) => _devices.Dispose();
    }

    public async Task SearchAsync()
    {
        SearchButton.IsEnabled = false;
        SearchButton.Content = Strings.Searching;
        try
        {
            var count = await _discovery.RefreshAsync(_kind);
            HintText.Text = $"{_description} {(count == 0 ? Strings.NoneFound : Strings.Found(count))}";
        }
        catch (Exception ex)
        {
            AppLogger.Write(ex);
            HintText.Text = Strings.SearchFailed(ex.Message);
        }
        SearchButton.Content = Strings.Search;
        SearchButton.IsEnabled = true;
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();

    private void DeviceList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args) => _devices.SaveOrder();

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not DeviceItem item) return;
        var original = item.Entry.OriginalName;
        var box = new TextBox { Text = item.DisplayName, PlaceholderText = original, Header = Strings.SrcName, Description = Strings.RenameHint(original) };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = Strings.RenameTitle,
            Content = box,
            PrimaryButtonText = Strings.Save,
            CloseButtonText = Strings.Cancel,
            DefaultButton = ContentDialogButton.Primary
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var name = box.Text.Trim();
        item.Entry.CustomName = name.Length == 0 || name == original ? null : name;
        _settings.NotifyChanged();
        _devices.Update();
    }

    private async void Forget_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not DeviceItem item) return;
        await _pipeline.RemoveAsync(item.Entry.Key);
        _devices.Update();
    }
}
