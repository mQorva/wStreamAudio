using System.Security.Cryptography;
using System.Text.Json;

namespace wStreamAudio.Infrastructure.Updates;

/// <summary>Signierter Eintrag des Update-Feeds auf www.mqorva.de (Vertrag: mQorva/website/scripts/desktop-release-contract.mjs).</summary>
public sealed record UpdateRelease(int SchemaVersion, string Product, string Version, string Platform,
    string Arch, string Path, long Size, string Sha256)
{
    public const string ProductId = "wstreamaudio";
    public const string FeedPath = "/downloads/" + ProductId + "/windows/x64/latest.json";
    public const int MaxMetadataBytes = 100000;
    private const long MaxInstallerBytes = 1024L * 1024 * 1024;
    private const string InstallerPrefix = ProductId + "-";
    private const string InstallerSuffix = ".exe";
    private const string PartialSuffix = ".exe.part";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Eine zweite Windows-Sitzung kann denselben Ordner nutzen; ihr laufender Download bleibt unangetastet.
    private static readonly TimeSpan InterruptedDownloadAge = TimeSpan.FromHours(1);

    public static string InstallerName(string version) => InstallerPrefix + version + InstallerSuffix;

    public static UpdateRelease Verify(byte[] bytes, string publicKey)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<Envelope>(bytes, Json);
            if (envelope is not { Payload: not null, Signature: not null }) throw new InvalidDataException("Ungültige Update-Antwort.");
            var payload = Convert.FromBase64String(envelope.Payload);
            using var rsa = RSA.Create();
            rsa.ImportFromPem(publicKey);
            if (!rsa.VerifyData(payload, Convert.FromBase64String(envelope.Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                throw new InvalidDataException("Die Herkunft des Updates konnte nicht bestätigt werden.");
            var release = JsonSerializer.Deserialize<UpdateRelease>(payload, Json);
            if (release is not { SchemaVersion: 1, Product: ProductId, Platform: "windows", Arch: "x64", Sha256.Length: 64 } ||
                !TryParseVersion(release.Version, out _) ||
                release.Path != $"/downloads/{ProductId}/windows/x64/{release.Version}/{InstallerName(release.Version)}" ||
                release.Size is < 2 or > MaxInstallerBytes || !release.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("Das Update passt nicht zu dieser App.");
            return release;
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            throw new InvalidDataException("Ungültige Update-Antwort.", ex);
        }
    }

    public static async Task<bool> MatchesAsync(string file, UpdateRelease release, CancellationToken ct)
    {
        if (!File.Exists(file) || new FileInfo(file).Length != release.Size) return false;
        await using var stream = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Entfernt installierte, überholte und abgebrochene Downloads; fremde Dateien im Ordner bleiben liegen.</summary>
    public static void CleanupCache(string folder, Version installed, Version? latest = null)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder, InstallerPrefix + "*.exe*"))
            {
                var name = System.IO.Path.GetFileName(file);
                var partial = name.EndsWith(PartialSuffix, StringComparison.OrdinalIgnoreCase);
                var suffix = partial ? PartialSuffix : InstallerSuffix;
                if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
                    !TryParseVersion(name[InstallerPrefix.Length..^suffix.Length], out var version)) continue;
                if (partial && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < InterruptedDownloadAge) continue;
                if (!partial && version > installed && (latest is null || version == latest)) continue;
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Setup läuft eventuell noch; der nächste Durchlauf räumt auf. */ }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Aufräumen darf die Prüfung nicht verhindern. */ }
    }

    private static bool TryParseVersion(string? text, out Version version)
    {
        var valid = System.Version.TryParse(text, out var parsed) && parsed is { Build: >= 0, Revision: < 0 } && parsed.ToString(3) == text;
        version = parsed ?? new Version();
        return valid;
    }

    private sealed record Envelope(string? Payload, string? Signature);
}
