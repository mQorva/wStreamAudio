using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Services;

namespace wStreamAudio.Views.Settings;

public sealed partial class AboutPage : Page
{
    private readonly IAppProfile _profile;

    public AboutPage(IAppProfile profile)
    {
        _profile = profile;
        InitializeComponent();
        Load();
    }

    private void Load()
    {
        VersionText.Text = AppInfo.Version;
        VersionCard.Description = _profile.CopyrightText;
        DataPathText.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), _profile.DataFolderName);
    }

    private void OpenLicense_Click(object sender, RoutedEventArgs e)
        => OpenLocal("LICENSE");

    private void OpenThirdParty_Click(object sender, RoutedEventArgs e)
        => OpenLocal("THIRD_PARTY_NOTICES.md");

    private static void OpenLocal(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, fileName);
        if (!File.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { /* still ignore */ }
    }
}
