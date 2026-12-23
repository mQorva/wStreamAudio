using Microsoft.UI.Xaml.Controls;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Settings;
using wStreamAudio.Core.Updates;
using wStreamAudio.Infrastructure.Updates;
using wStreamAudio.Localization;

namespace wStreamAudio.Views.Settings;

public sealed partial class GeneralPage : Page
{
    private readonly ISettingsService _settings;
    private readonly IAutostartService _autostart;
    private readonly AppUpdater? _updater = App.Instance?.Updater;
    private bool _suppress;

    public GeneralPage(ISettingsService settings, IAutostartService autostart)
    {
        _settings = settings;
        _autostart = autostart;
        InitializeComponent();
        ApplyTexts();
        Strings.LanguageChanged += OnLanguageChanged;
        // Mini-Fenster-Sichtbarkeit kann auch vom Tray oder vom Popup selbst gewechselt werden;
        // wir lauschen am Sichtbarkeits-Event der App, damit der Toggle live mitläuft.
        if (App.Instance is not null) App.Instance.QuickPopupVisibilityChanged += OnQuickPopupVisibilityChanged;
        if (_updater is not null) _updater.Changed += OnUpdaterChanged;
        Unloaded += (_, _) =>
        {
            if (_updater is not null) _updater.Changed -= OnUpdaterChanged;
            Strings.LanguageChanged -= OnLanguageChanged;
            if (App.Instance is not null) App.Instance.QuickPopupVisibilityChanged -= OnQuickPopupVisibilityChanged;
        };
        Load();
    }

    private void OnQuickPopupVisibilityChanged(object? sender, EventArgs e)
        => DispatcherQueue.TryEnqueue(SyncMiniWindowToggle);

    private void SyncMiniWindowToggle()
    {
        _suppress = true;
        try { MiniWindowToggle.IsOn = App.Instance?.IsQuickPopupVisible == true; }
        finally { _suppress = false; }
    }

    private void OnLanguageChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(ApplyTexts);

    private void ApplyTexts()
    {
        AutostartCard.Header = Strings.GenAutostartHeader;
        AutostartCard.Description = Strings.GenAutostartDesc;
        LaunchHiddenCard.Header = Strings.GenLaunchHiddenHeader;
        LaunchHiddenCard.Description = Strings.GenLaunchHiddenDesc;
        ResumePlaybackCard.Header = Strings.GenResumePlaybackHeader;
        ResumePlaybackCard.Description = Strings.GenResumePlaybackDesc;
        ResumePlaybackToggle.OnContent = Strings.On;
        ResumePlaybackToggle.OffContent = Strings.Off;
        MiniWindowCard.Header = Strings.GenMiniWindowHeader;
        MiniWindowCard.Description = Strings.GenMiniWindowDesc;
        MiniWindowToggle.OnContent = Strings.On;
        MiniWindowToggle.OffContent = Strings.Off;
        AutoActivateCard.Header = Strings.GenAutoActivateHeader;
        AutoActivateCard.Description = Strings.GenAutoActivateDesc;
        AutoActivateToggle.OnContent = Strings.On;
        AutoActivateToggle.OffContent = Strings.Off;
        ThemeCard.Header = Strings.GenThemeHeader;
        ThemeCard.Description = Strings.GenThemeDesc;
        ThemeSystemItem.Content = Strings.GenThemeSystem;
        ThemeLightItem.Content = Strings.GenThemeLight;
        ThemeDarkItem.Content = Strings.GenThemeDark;
        LanguageCard.Header = Strings.GenLanguageHeader;
        LanguageCard.Description = Strings.GenLanguageDesc;
        LangDeItem.Content = Strings.GenLanguageDe;
        LangEnItem.Content = Strings.GenLanguageEn;
        UpdateTitle.Text = Strings.UpdTitle;
        UpdateStatusCard.Header = Strings.UpdStatus;
        CheckUpdateButton.Content = Strings.UpdCheck;
        InstallUpdateButton.Content = Strings.UpdInstall;
        UpdateModeCard.Header = Strings.UpdMode;
        UpdateManualItem.Content = Strings.UpdModeManual;
        UpdateStartItem.Content = Strings.UpdModeStart;
        UpdateTimeItem.Content = Strings.UpdModeTime;
        UpdateTimeCard.Header = Strings.UpdTime;
        DisplayUpdate();

        AutostartToggle.OnContent = Strings.On;
        AutostartToggle.OffContent = Strings.Off;
        LaunchHiddenToggle.OnContent = Strings.On;
        LaunchHiddenToggle.OffContent = Strings.Off;
    }

    private void Load()
    {
        _suppress = true;
        var s = _settings.Current.General;
        AutostartToggle.IsOn = _autostart.IsEnabled();
        LaunchHiddenToggle.IsOn = s.LaunchMinimizedToTray;
        ResumePlaybackToggle.IsOn = s.ResumePlaybackOnStart;
        MiniWindowToggle.IsOn = App.Instance?.IsQuickPopupVisible == true;
        AutoActivateToggle.IsOn = s.AutoActivateNewDevices;
        ThemeBox.SelectedIndex = s.Theme switch
        {
            AppTheme.Light => 1,
            AppTheme.Dark => 2,
            _ => 0
        };
        LanguageBox.SelectedIndex = string.Equals(s.LanguageCode, "en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        UpdateModeBox.SelectedIndex = (int)s.UpdateMode;
        UpdateTimePicker.Time = UpdateSchedule.NormalizeTime(s.UpdateTime);
        DisplayUpdate();
        _suppress = false;
    }

    private void AutostartToggle_Toggled(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (_suppress) return;
        _autostart.SetEnabled(AutostartToggle.IsOn);
        _settings.Current.General.Autostart = AutostartToggle.IsOn;
        _settings.NotifyChanged();
    }

    private void LaunchHiddenToggle_Toggled(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (_suppress) return;
        _settings.Current.General.LaunchMinimizedToTray = LaunchHiddenToggle.IsOn;
        _settings.NotifyChanged();
    }

    private void ResumePlaybackToggle_Toggled(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (_suppress) return;
        _settings.Current.General.ResumePlaybackOnStart = ResumePlaybackToggle.IsOn;
        _settings.NotifyChanged();
    }

    private void AutoActivateToggle_Toggled(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (_suppress) return;
        _settings.Current.General.AutoActivateNewDevices = AutoActivateToggle.IsOn;
        _settings.NotifyChanged();
    }

    private void MiniWindowToggle_Toggled(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (_suppress) return;
        var app = App.Instance;
        if (app is null) return;
        // Toggle steuert nur die Sichtbarkeit (QuickPopupOpen). Pin (Always-on-top) ist
        // davon getrennt und wird im Mini-Fenster selbst gesetzt. ShowAtTray/CloseButton
        // persistieren QuickPopupOpen — wir müssen es hier also nicht selbst schreiben.
        if (MiniWindowToggle.IsOn) _ = app.ShowQuickPopupAsync();
        else app.HideQuickPopup();
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress) return;
        _settings.Current.General.Theme = ThemeBox.SelectedIndex switch
        {
            1 => AppTheme.Light,
            2 => AppTheme.Dark,
            _ => AppTheme.System
        };
        _settings.NotifyChanged();
        App.Instance?.ApplyThemeToAllWindows();
    }

    private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress) return;
        var code = LanguageBox.SelectedIndex == 1 ? "en" : "de";
        _settings.Current.General.LanguageCode = code;
        _settings.NotifyChanged();
        Strings.SetLanguage(code);
    }

    private void OnUpdaterChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(DisplayUpdate);

    private void DisplayUpdate()
    {
        UpdateTimeCard.Visibility = _settings.Current.General.UpdateMode == UpdateInstallMode.Time
            ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
        UpdateStatusCard.Description = _updater is { IsInstalled: true }
            ? Strings.UpdInstalled(_updater.InstalledVersion, StatusText(_updater.Status))
            : Strings.UpdNotInstalled;
        CheckUpdateButton.IsEnabled = _updater is { IsInstalled: true, IsBusy: false };
        InstallUpdateButton.Visibility = _updater is { IsReady: true }
            ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    }

    private static string StatusText(UpdateStatus status) => status.Phase switch
    {
        UpdatePhase.Checking => Strings.UpdStatusChecking,
        UpdatePhase.Downloading => Strings.UpdStatusDownloading(status.Version, status.Percent),
        UpdatePhase.Current => Strings.UpdStatusCurrent,
        UpdatePhase.Ready => Strings.UpdStatusReady(status.Version),
        UpdatePhase.Installing => Strings.UpdStatusInstalling(status.Version),
        UpdatePhase.InstallFailed => Strings.UpdStatusInstallFailed(status.Version),
        UpdatePhase.NotPublished => Strings.UpdStatusNotPublished,
        UpdatePhase.Unreachable => Strings.UpdStatusUnreachable,
        UpdatePhase.Rejected => Strings.UpdStatusRejected,
        UpdatePhase.Failed => Strings.UpdStatusFailed,
        _ => Strings.UpdStatusNotChecked
    };

    private async void CheckUpdate_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (_updater is not null) await _updater.CheckAsync();
    }

    private async void InstallUpdate_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = Strings.UpdConfirmTitle,
            Content = Strings.UpdConfirmBody,
            PrimaryButtonText = Strings.UpdInstall,
            CloseButtonText = Strings.Cancel,
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && _updater is not null) await _updater.InstallAsync();
    }

    private void UpdateModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || UpdateModeBox.SelectedIndex < 0) return;
        _settings.Current.General.UpdateMode = (UpdateInstallMode)UpdateModeBox.SelectedIndex;
        _settings.NotifyChanged();
        DisplayUpdate();
    }

    private void UpdateTimePicker_TimeChanged(object sender, TimePickerValueChangedEventArgs e)
    {
        if (_suppress) return;
        _settings.Current.General.UpdateTime = e.NewTime;
        _settings.NotifyChanged();
    }
}
