using System.Runtime.CompilerServices;
using wStreamAudio.Infrastructure.Logging;

namespace wStreamAudio.Infrastructure.Tests;

internal static class TestLog
{
    /// <summary>Hält Testläufe aus dem Protokoll der installierten App heraus.</summary>
    [ModuleInitializer]
    internal static void Redirect() => AppLogger.Configure("tests", Path.Combine(Path.GetTempPath(), "wStreamAudio.Tests"));
}
