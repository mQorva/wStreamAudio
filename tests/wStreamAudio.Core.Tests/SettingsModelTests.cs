using System.Text.Json;
using System.Text.Json.Serialization;
using wStreamAudio.Core.Models;
using wStreamAudio.Core.Settings;
using Xunit;

namespace wStreamAudio.Core.Tests;

public class SettingsModelTests
{
    private static JsonSerializerOptions Options => new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    [Fact]
    public void Roundtrip_preserves_player_trim_and_capture_profiles()
    {
        var model = new SettingsModel();
        model.Players.Add(new PersistedPlayer
        {
            Id = "00:04:20:11:22:33",
            CustomName = "Wohnzimmer",
            TrimPercent = 80,
            InActiveSyncGroup = true
        });
        model.CaptureProfiles.Add(new CaptureProfile
        {
            Name = "SPDIF Hi-Q",
            FollowDefaultEndpoint = false,
            EndpointId = "{0.0.0.00000000}.{abc}",
            EndpointDisplayName = "SPDIF Out"
        });
        model.ActiveCaptureProfileId = model.CaptureProfiles[0].Id;

        var json = JsonSerializer.Serialize(model, Options);
        var roundTrip = JsonSerializer.Deserialize<SettingsModel>(json, Options);

        Assert.NotNull(roundTrip);
        Assert.Single(roundTrip!.Players);
        Assert.Equal(80, roundTrip.Players[0].TrimPercent);
        Assert.True(roundTrip.Players[0].InActiveSyncGroup);
        Assert.Equal("Wohnzimmer", roundTrip.Players[0].CustomName);
        Assert.Single(roundTrip.CaptureProfiles);
        Assert.Equal("SPDIF Out", roundTrip.CaptureProfiles[0].EndpointDisplayName);
        Assert.Equal(roundTrip.CaptureProfiles[0].Id, roundTrip.ActiveCaptureProfileId);
    }
}
