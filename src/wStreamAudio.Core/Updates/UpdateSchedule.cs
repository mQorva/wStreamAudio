namespace wStreamAudio.Core.Updates;

public enum UpdateInstallMode { Manual, Start, Time }

/// <summary>Vom Nutzer gewählter Installationszeitpunkt. <see cref="Time"/> gilt nur im Modus <see cref="UpdateInstallMode.Time"/>.</summary>
public sealed record UpdateSchedule(UpdateInstallMode Mode, TimeSpan Time)
{
    public static readonly TimeSpan DefaultTime = TimeSpan.FromHours(3);

    public static TimeSpan NormalizeTime(TimeSpan time) =>
        time < TimeSpan.Zero || time >= TimeSpan.FromDays(1) ? DefaultTime : time;
}
