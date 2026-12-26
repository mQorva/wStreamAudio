using wStreamAudio.Core.Models;
using wStreamAudio.Core.Settings;
using Xunit;

namespace wStreamAudio.Core.Tests;

public class DeviceMergeTests
{
    private static AirPlayDevice Receiver(string id, string name, string host, int port) =>
        new() { Id = id, FriendlyName = name, Host = host, Port = port, EncryptionTypes = "0,1" };

    [Fact]
    public void AirPlay_keeps_receivers_apart_that_share_an_address()
    {
        var settings = new SettingsModel();
        DeviceMerge.AirPlay(settings, [Receiver("A", "Bad", "192.0.2.6", 1), Receiver("B", "Kind", "192.0.2.6", 2)]);
        DeviceMerge.AirPlay(settings, [Receiver("A", "Bad", "192.0.2.6", 11), Receiver("B", "Kind", "192.0.2.6", 12)]);

        Assert.Equal([("A", "Bad", 11), ("B", "Kind", 12)], settings.AirPlayDevices.Select(a => (a.Id, a.FriendlyName, a.Port)));
        Assert.Equal([1, 2], settings.AirPlayDevices.Select(a => a.SortOrder));
    }

    [Fact]
    public void AirPlay_joins_entries_of_one_receiver_and_keeps_the_choice()
    {
        var settings = new SettingsModel();
        settings.AirPlayDevices.Add(new() { Id = "00:06:78", FriendlyName = "Kino", Host = "192.0.2.29", IsEnabled = false, CustomName = "Heimkino" });
        settings.AirPlayDevices.Add(new() { Id = "ff0c-pi", FriendlyName = "Kino", Host = "192.0.2.29", IsPlayActive = true, VolumePercent = 33 });

        DeviceMerge.AirPlay(settings, [Receiver("000678", "Kino", "192.0.2.29", 7000)]);

        var entry = Assert.Single(settings.AirPlayDevices);
        Assert.Equal(("000678", true, 33, "Heimkino"), (entry.Id, entry.IsPlayActive, entry.VolumePercent, entry.CustomName));
    }

    [Fact]
    public void New_devices_follow_the_auto_activate_setting()
    {
        var settings = new SettingsModel();
        settings.General.AutoActivateNewDevices = false;
        DeviceMerge.Players(settings, [new PlayerSnapshot { Id = "1", Name = "Bad", Ip = "192.0.2.1" }]);
        Assert.False(Assert.Single(settings.Players).IsEnabled);
    }
}
