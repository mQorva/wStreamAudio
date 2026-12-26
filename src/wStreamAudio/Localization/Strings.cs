namespace wStreamAudio.Localization;

/// <summary>
/// Zentrale UI-Texte in Deutsch und Englisch. Seiten binden sie per x:Bind und entstehen bei jeder Navigation neu.
/// Was einen Sprachwechsel offen übersteht, hängt an <see cref="LanguageChanged"/>.
/// </summary>
public static class Strings
{
    public static event EventHandler? LanguageChanged;

    private static string _code = "de";

    /// <summary>Setzt den Sprachcode ("de"/"en") und feuert <see cref="LanguageChanged"/>.</summary>
    public static void SetLanguage(string code)
    {
        var normalized = string.Equals(code, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "de";
        if (_code == normalized) return;
        _code = normalized;
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    private static bool De => _code == "de";

    // ===== Settings Window — Nav =====
    public static string NavGeneral => De ? "Allgemein" : "General";
    public static string NavAudio => De ? "Audio-Quelle" : "Audio source";
    public static string NavLms => De ? "Dienste" : "Services";
    public static string NavStreaming => De ? "Streaming" : "Streaming";
    public static string NavAbout => De ? "Über" : "About";

    // ===== Common =====
    public static string On => De ? "an" : "On";
    public static string Off => De ? "aus" : "Off";
    public static string Save => De ? "speichern" : "Save";
    public static string Cancel => De ? "abbrechen" : "Cancel";

    // ===== General page =====
    public static string GenAutostartHeader => De ? "mit Windows starten" : "Start with Windows";
    public static string GenAutostartDesc => De ? "wStreamAudio läuft automatisch beim Login." : "wStreamAudio runs automatically at login.";
    public static string GenLaunchHiddenHeader => De ? "beim Start minimieren" : "Start minimized";
    public static string GenLaunchHiddenDesc => De ? "Kein Fenster beim Start öffnen, direkt ins Tray." : "Don't open a window at launch — go straight to the tray.";
    public static string GenAutoActivateHeader => De ? "neue Geräte automatisch aktivieren" : "Auto-activate new devices";
    public static string GenAutoActivateDesc => De
        ? "Frisch entdeckte Player, DLNA-Renderer und AirPlay-Empfänger landen sofort im Mini-Fenster."
        : "Newly discovered players, DLNA renderers and AirPlay receivers show up in the mini window immediately.";
    public static string GenResumePlaybackHeader => De ? "Wiedergabe beim Start fortsetzen" : "Resume playback on start";
    public static string GenResumePlaybackDesc => De
        ? "Wenn beim Beenden gestreamt wurde, läuft der Stream beim nächsten Start automatisch wieder los."
        : "If the stream was running at exit, it resumes automatically on next start.";
    public static string GenMiniWindowHeader => De ? "Mini-Fenster anzeigen" : "Show mini window";
    public static string GenMiniWindowDesc => De
        ? "Zeigt Wiedergabe, Geräte und Lautstärken in einem kleinen Fenster."
        : "Shows playback, devices and volumes in a small window.";
    public static string GenThemeHeader => De ? "Farbschema" : "Theme";
    public static string GenThemeSystem => De ? "System" : "System";
    public static string GenThemeLight => De ? "hell" : "Light";
    public static string GenThemeDark => De ? "dunkel" : "Dark";
    public static string GenLanguageHeader => De ? "Sprache" : "Language";
    public static string GenLanguageDe => De ? "Deutsch" : "German";
    public static string GenLanguageEn => De ? "Englisch" : "English";

    // ===== Updates (Seite Allgemein) =====
    public static string UpdTitle => De ? "Updates" : "Updates";
    public static string UpdInstalled(string version, string status) => De ? $"Installierte Version: {version}\n{status}" : $"Installed version: {version}\n{status}";
    public static string UpdNotInstalled => De ? "Updates sind nur in der installierten Version verfügbar." : "Updates are only available in the installed version.";
    public static string UpdStatus => De ? "Update-Status" : "Update status";
    public static string UpdCheck => De ? "nach neuer Version suchen" : "Check for updates";
    public static string UpdInstall => De ? "Update installieren" : "Install update";
    public static string UpdMode => De ? "Installation" : "Installation";
    public static string UpdModeManual => De ? "manuell" : "Manual";
    public static string UpdModeStart => De ? "beim Programmstart" : "At app start";
    public static string UpdModeTime => De ? "zu einer festen Zeit" : "At a fixed time";
    public static string UpdTime => De ? "Uhrzeit" : "Time";
    public static string UpdConfirmTitle => De ? "Update jetzt installieren?" : "Install update now?";
    public static string UpdConfirmBody => De ? "wStreamAudio wird dafür beendet und danach wieder gestartet. Ein laufender Stream wird unterbrochen." : "wStreamAudio closes and restarts after the installation. A running stream is interrupted.";
    public static string UpdStatusNotChecked => De ? "noch nicht geprüft" : "Not checked yet";
    public static string UpdStatusChecking => De ? "wird geprüft …" : "Checking …";
    public static string UpdStatusDownloading(string version, int percent) => De ? $"Version {version} wird heruntergeladen … {percent} %" : $"Downloading version {version} … {percent}%";
    public static string UpdStatusCurrent => De ? "auf dem neuesten Stand" : "Up to date";
    public static string UpdStatusReady(string version) => De ? $"Version {version} bereit zur Installation" : $"Version {version} is ready to install";
    public static string UpdStatusInstalling(string version) => De ? $"Version {version} wird installiert …" : $"Installing version {version} …";
    public static string UpdStatusInstallFailed(string version) => De ? $"Version {version} konnte nicht installiert werden. Bitte erneut versuchen." : $"Version {version} could not be installed. Please try again.";
    public static string UpdStatusNotPublished => De ? "noch kein Update veröffentlicht" : "No update published yet";
    public static string UpdStatusUnreachable => De ? "Update-Server nicht erreichbar" : "Update server not reachable";
    public static string UpdStatusRejected => De ? "Das Update konnte nicht bestätigt werden. Bitte erneut suchen." : "The update could not be verified. Please check again.";
    public static string UpdStatusFailed => De ? "Das Update ist fehlgeschlagen. Bitte erneut versuchen." : "The update failed. Please try again.";

    // ===== Wiedergabe =====
    public static string Play => De ? "abspielen" : "Play";
    public static string Pause => De ? "anhalten" : "Stop";
    public static string Starting => De ? "startet …" : "Starting …";
    public static string Stopping => De ? "stoppt …" : "Stopping …";
    public static string PlayPauseTip => De ? "Stream abspielen oder anhalten" : "Play or stop the stream";
    public static string StreamDesc => De ? "Startet die Aufnahme und spielt auf allen Geräten mit eingeschaltetem Lautsprecher. Das Häkchen zeigt ein Gerät im Mini-Fenster an." : "Starts the capture and plays on every device whose speaker is switched on. The check mark shows a device in the mini window.";
    public static string LevelHeader => De ? "Audio-Pegel" : "Audio level";
    public static string LevelInactive => De ? "Der Stream läuft nicht." : "The stream isn't running.";
    public static string LevelActive => De ? "Bewegt sich der Balken nicht, liefert die Audio-Quelle keinen Ton." : "If the bar doesn't move, the audio source isn't producing sound.";

    // ===== Geräte =====
    public static string LmsHeader => De ? "SqueezeBox" : "SqueezeBox";
    public static string LmsDesc => De ? "Player am LMS spielen synchron." : "Players on the LMS play in sync.";
    public static string DlnaHeader => De ? "DLNA" : "DLNA";
    public static string DlnaDesc => De ? "Fernseher und AV-Receiver ohne LMS, nicht synchron mit anderen Geräten." : "TVs and AV receivers without LMS, not in sync with other devices.";
    public static string AirPlayHeader => De ? "AirPlay" : "AirPlay";
    public static string AirPlayDesc => De ? "AirPlay-1-Empfänger ohne LMS, nicht synchron mit anderen Geräten." : "AirPlay 1 receivers without LMS, not in sync with other devices.";
    public static string Search => De ? "Geräte suchen" : "Find devices";
    public static string Searching => De ? "sucht …" : "Searching …";
    public static string NoneFound => De ? "Keine Geräte gefunden." : "No devices found.";
    public static string NothingEnabled => De ? "Alle Dienste sind ausgeschaltet. Unter 'Dienste' lassen sie sich einschalten." : "All services are switched off. You can switch them on under 'Services'.";
    public static string DevSpeaker => De ? "Stream auf diesem Gerät abspielen" : "Play the stream on this device";
    public static string DevVolume => De ? "Lautstärke" : "Volume";
    public static string DevInMini => De ? "im Mini-Fenster" : "In mini window";
    public static string DevInMiniTip => De ? "Ohne Häkchen erscheint das Gerät nicht im Mini-Fenster und spielt nicht mit." : "Without the check mark, the device is hidden from the mini window and doesn't play.";
    public static string DevMore => De ? "weitere Aktionen" : "More actions";
    public static string DevRename => De ? "umbenennen …" : "Rename …";
    public static string DevForget => De ? "aus der Liste entfernen" : "Remove from list";
    public static string RenameTitle => De ? "Gerät umbenennen" : "Rename device";
    public static string DevOffline => De ? "offline" : "Offline";
    public static string DevOnline => De ? "online" : "Online";
    public static string DevPlaying => De ? "spielt" : "Playing";

    // ===== Mini-Fenster und Tray =====
    public static string MiniEmpty => De ? "Noch keine Geräte ausgewählt." : "No devices selected yet.";
    public static string MiniPin => De ? "immer im Vordergrund halten" : "Keep on top";
    public static string MiniUnpin => De ? "nicht mehr im Vordergrund halten" : "Don't keep on top";
    public static string MiniClose => De ? "schließen" : "Close";
    public static string Settings => De ? "Einstellungen" : "Settings";
    public static string TrayActive => De ? "Stream aktiv" : "Stream active";
    public static string TrayReady => De ? "bereit" : "Ready";
    public static string TrayMini => De ? "Mini-Fenster" : "Mini window";

    // ===== Audio-Quelle =====
    public static string SrcDesc => De ? "Die Quelle bestimmt, welches Wiedergabegerät für den Stream abgegriffen wird. Ein Wechsel wirkt sofort." : "The source determines which playback device is captured for the stream. Changes apply immediately.";
    public static string SrcDefaultName => De ? "Windows-Standardgerät" : "Windows default device";
    public static string SrcActive => De ? "aktive Quelle" : "Active source";
    public static string SrcAdd => De ? "neue Quelle" : "New source";
    public static string SrcEdit => De ? "bearbeiten …" : "Edit …";
    public static string SrcUse => De ? "verwenden" : "Use";
    public static string SrcDelete => De ? "löschen" : "Delete";
    public static string SrcUnavailable => De ? "nicht verfügbar" : "Not available";
    public static string SrcEditTitle => De ? "Audio-Quelle bearbeiten" : "Edit audio source";
    public static string SrcName => De ? "Name" : "Name";
    public static string SrcFollow => De ? "dem Windows-Standardgerät folgen" : "Follow the Windows default device";
    public static string SrcDevice => De ? "Wiedergabegerät" : "Playback device";
    public static string SrcNoName => De ? "Bitte einen Namen vergeben." : "Please enter a name.";
    public static string SrcNoDevice => De ? "Bitte ein Wiedergabegerät auswählen." : "Please select a playback device.";

    // ===== Dienste =====
    public static string SvcServerHeader => De ? "Stream-Server" : "Stream server";
    public static string SvcServerDesc => De ? "Hier holen LMS und DLNA-Geräte den Ton ab." : "LMS and DLNA devices fetch the audio from here.";
    public static string SvcUrl => De ? "Stream-URL" : "Stream URL";
    public static string SvcUrlDesc => De ? "Die Geräte bekommen sie automatisch." : "Devices receive it automatically.";
    public static string SvcUrlInactive => De ? "Der Stream läuft nicht." : "The stream isn't running.";
    public static string SvcOpen => De ? "im Browser öffnen" : "Open in browser";
    public static string SvcTest => De ? "lokal testen" : "Test locally";
    public static string SvcTesting => De ? "Test läuft …" : "Testing …";
    public static string SvcTestOk => De ? "Der Stream liefert Daten." : "The stream is delivering data.";
    public static string SvcTestEmpty => De ? "Der Server antwortet, liefert aber keine Daten." : "The server responds but delivers no data.";
    public static string SvcPort => De ? "HTTP-Port" : "HTTP port";
    public static string SvcPortDesc => De ? "Standard: 8721. Ein neuer Port gilt ab dem nächsten Start des Streams." : "Default: 8721. A new port applies the next time the stream starts.";
    public static string SvcFirewall => De ? "Firewall-Regel automatisch setzen" : "Set firewall rule automatically";
    public static string SvcFirewallDesc => De ? "Gibt den Port in der Windows-Firewall frei. Windows fragt dabei nach Administratorrechten." : "Opens the port in Windows Firewall. Windows asks for administrator rights.";
    public static string SvcLmsHeader => De ? "SqueezeBox (LMS)" : "SqueezeBox (LMS)";
    public static string SvcLmsDesc => De ? "Synchrone Wiedergabe auf Playern am Lyrion / Logitech Media Server." : "Synchronized playback on players of a Lyrion / Logitech Media Server.";
    public static string SvcLmsHost => De ? "LMS-Adresse" : "LMS address";
    public static string SvcLmsHostDesc => De ? "Hostname oder IP-Adresse." : "Host name or IP address.";
    public static string SvcLmsPort => De ? "LMS-Port" : "LMS port";
    public static string SvcLmsPortDesc => De ? "Standard: 9000." : "Default: 9000.";
    public static string SvcLmsTest => De ? "Verbindung testen" : "Test connection";
    public static string SvcDlnaHeader => De ? "DLNA / UPnP" : "DLNA / UPnP";
    public static string SvcDlnaDesc => De ? "Direkte Wiedergabe auf Fernsehern und AV-Receivern." : "Direct playback on TVs and AV receivers.";
    public static string SvcAirPlayHeader => De ? "AirPlay" : "AirPlay";
    public static string SvcAirPlayDesc => De ? "Direkte Wiedergabe auf AirPlay-1-Empfängern. HomePod und Apple TV verlangen AirPlay 2 und werden nicht unterstützt." : "Direct playback on AirPlay 1 receivers. HomePod and Apple TV require AirPlay 2 and aren't supported.";
    public static string SvcAuto => De ? "Geräte automatisch suchen" : "Find devices automatically";
    public static string SvcAutoDesc => De ? "Sucht bei jedem Öffnen der Streaming-Seite." : "Searches whenever the streaming page is opened.";
    public static string SvcBuffer => De ? "Puffer (ms)" : "Buffer (ms)";
    public static string SvcBufferDesc => De ? "Mehr Puffer verhindert Aussetzer, erhöht aber die Verzögerung. Üblich sind 1000 bis 4000." : "A larger buffer prevents dropouts but adds delay. Typical values are 1000 to 4000.";
    public static string LmsTestInvalid => De ? "Die Adresse oder der Port ist ungültig." : "The address or port is invalid.";
    public static string LmsTestTimeout => De ? "Der LMS antwortet nicht." : "The LMS doesn't respond.";
    public static string LmsTestNotLms => De ? "Unter dieser Adresse antwortet kein LMS." : "No LMS responds at this address.";

    // ===== Über =====
    public static string AboutVersion => De ? "Version" : "Version";
    public static string AboutLicense => De ? "Lizenz" : "License";
    public static string AboutLicenseDesc => De ? "wStreamAudio steht unter der MIT-Lizenz." : "wStreamAudio is released under the MIT license.";
    public static string AboutLicenseOpen => De ? "Lizenz öffnen" : "Open license";
    public static string AboutThirdParty => De ? "Drittanbieter-Komponenten" : "Third-party components";
    public static string AboutThirdPartyDesc => De ? "Liste aller eingebundenen Pakete." : "List of all included packages.";
    public static string AboutThirdPartyOpen => De ? "Hinweise öffnen" : "Open notices";
    public static string AboutData => De ? "lokale Daten" : "Local data";
    public static string AboutDataDesc => De ? "Speicherort von Einstellungen und Protokollen." : "Location of settings and logs.";
    public static string AboutTitle => De ? "Über wStreamAudio" : "About wStreamAudio";
    public static string AboutClose => De ? "zum Schließen klicken" : "Click to close";
    public static string AboutText => De ? "Nimmt den Ton des PCs auf und spielt ihn auf SqueezeBox-Playern, DLNA-Geräten und AirPlay-1-Empfängern im Heimnetz." : "Captures the PC's sound and plays it on SqueezeBox players, DLNA devices and AirPlay 1 receivers on your home network.";

    // ===== Texte mit Werten =====
    public static string PlaybackFailed(string detail) => De ? $"Wiedergabe nicht möglich: {detail}" : $"Playback failed: {detail}";
    public static string SourceFailed(string detail) => De ? $"Kein Ton von der Audio-Quelle: {detail}" : $"No sound from the audio source: {detail}";
    public static string DevicesFailed(string names) => De ? $"Nicht erreichbar: {names}" : $"Not reachable: {names}";
    public static string SearchFailed(string detail) => De ? $"Suche nicht möglich: {detail}" : $"Search failed: {detail}";
    public static string Found(int count) => De ? (count == 1 ? "1 Gerät gefunden." : $"{count} Geräte gefunden.") : (count == 1 ? "1 device found." : $"{count} devices found.");
    public static string DevFailed(string detail) => De ? $"Fehler: {detail}" : $"Error: {detail}";
    public static string RenameHint(string original) => De ? $"Leer lassen für den Originalnamen '{original}'." : $"Leave empty for the original name '{original}'.";
    public static string TrayExit(string app) => De ? $"{app} beenden" : $"Quit {app}";
    public static string SrcFollows(string device) => De ? $"Folgt dem Windows-Standardgerät, zurzeit {device}." : $"Follows the Windows default device, currently {device}.";
    public static string LmsTestOk(string version) => De ? $"Verbunden mit LMS {version}." : $"Connected to LMS {version}.";
    public static string LmsTestUnreachable(string detail) => De ? $"Nicht erreichbar: {detail}" : $"Not reachable: {detail}";
    public static string TestFailed(string detail) => De ? $"Der Test ist fehlgeschlagen: {detail}" : $"The test failed: {detail}";
}
