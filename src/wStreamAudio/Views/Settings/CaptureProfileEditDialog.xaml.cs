using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Localization;

namespace wStreamAudio.Views.Settings;

public sealed partial class CaptureProfileEditDialog : ContentDialog
{
    private readonly CaptureProfile _profile;

    public CaptureProfileEditDialog(CaptureProfile profile, IAudioEndpointCatalog catalog)
    {
        _profile = profile;
        InitializeComponent();

        var devices = catalog.EnumerateRenderEndpoints().ToList();
        // Ein gerade nicht angeschlossenes Gerät bleibt wählbar, sonst ginge es beim Speichern verloren.
        if (!profile.FollowDefaultEndpoint && profile.EndpointId is { } id && devices.All(d => d.Id != id))
            devices.Add(new AudioEndpointInfo(id, profile.EndpointDisplayName ?? id, false));

        NameBox.Text = profile.Name;
        EndpointBox.ItemsSource = devices;
        EndpointBox.SelectedItem = devices.FirstOrDefault(d => d.Id == profile.EndpointId) ?? devices.FirstOrDefault(d => d.IsDefault);
        FollowDefaultBox.IsChecked = profile.FollowDefaultEndpoint;
        PrimaryButtonClick += OnPrimary;
    }

    private void FollowDefault_Changed(object sender, RoutedEventArgs e) => EndpointBox.IsEnabled = FollowDefaultBox.IsChecked != true;

    private void OnPrimary(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var follow = FollowDefaultBox.IsChecked == true;
        var device = follow ? null : EndpointBox.SelectedItem as AudioEndpointInfo;
        var name = NameBox.Text.Trim();
        var error = name.Length == 0 ? Strings.SrcNoName : !follow && device is null ? Strings.SrcNoDevice : null;
        if (error is not null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            args.Cancel = true;
            return;
        }
        _profile.Name = name;
        _profile.FollowDefaultEndpoint = follow;
        _profile.EndpointId = device?.Id;
        _profile.EndpointDisplayName = device?.DisplayName;
    }
}
