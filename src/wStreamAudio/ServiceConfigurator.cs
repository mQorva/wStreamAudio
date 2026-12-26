using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Infrastructure.Audio;
using wStreamAudio.Infrastructure.Autostart;
using wStreamAudio.Infrastructure.Firewall;
using wStreamAudio.Infrastructure.Dlna;
using wStreamAudio.Infrastructure.Lms;
using wStreamAudio.Infrastructure.Settings;
using wStreamAudio.Infrastructure.SingleInstance;
using wStreamAudio.Infrastructure.Streaming;
using wStreamAudio.Profile;

namespace wStreamAudio;

internal static class ServiceConfigurator
{
    public static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddDebug());

        // Profile / App-Identität
        services.AddSingleton<IAppProfile, WStreamAudioProfile>();

        // Persistenz
        services.AddSingleton<ISettingsService, SettingsService>();

        // Plattform-Services
        services.AddSingleton<IAutostartService, WindowsAutostartService>();
        services.AddSingleton<ISingleInstance, NamedPipeSingleInstance>();
        services.AddSingleton<IFirewallService, NetshFirewallService>();

        // Audio
        services.AddSingleton<IAudioEndpointCatalog, WindowsAudioEndpointCatalog>();
        services.AddSingleton<IAudioCapture, WasapiLoopbackSource>();
        services.AddSingleton<ISystemMute, WindowsMuteMonitor>();

        // Streaming
        services.AddSingleton<IStreamServer, HttpStreamServer>();

        // LMS
        services.AddHttpClient<ILmsClient, LmsJsonRpcClient>();
        services.AddSingleton<IAirPlayDiscovery, Infrastructure.AirPlay.AirPlayDiscovery>();
        services.AddSingleton<IAirPlaySender, Infrastructure.AirPlay.RaopSender>();

        // DLNA (native Steuerung von MediaRenderern)
        services.AddHttpClient<IDlnaService, DlnaService>();

        // Pipeline
        services.AddSingleton<StreamPipelineCoordinator>();
        services.AddSingleton<DeviceDiscovery>();

        return services.BuildServiceProvider();
    }
}
