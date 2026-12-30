using System.Net;
using System.Text;
using System.Text.Json;
using AirPlayServer;

static void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new Exception(message);
    }
}

static void Reject(Action parse)
{
    try { parse(); }
    catch (InvalidDataException) { return; }
    throw new Exception("Invalid release data was accepted.");
}

static string ReleaseJson(string tag, bool prerelease = false, string? page = null, string body = "Test notes") =>
    JsonSerializer.Serialize(new
    {
        tag_name = tag,
        draft = false,
        prerelease,
        body,
        html_url = page ?? $"{AppBranding.ReleasesUrl}/tag/{tag}",
    });

static UpdateInfo? Release(string tag, bool prerelease = false, string? page = null, string body = "Test notes", Version? current = null) =>
    current == null
        ? UpdateChecker.ParseRelease(ReleaseJson(tag, prerelease, page, body))
        : UpdateChecker.ParseRelease(ReleaseJson(tag, prerelease, page, body), current);

static async Task<UpdateCheckResult> CheckWithStub(Func<HttpResponseMessage> responder, Version currentVersion)
{
    using HttpClient client = new(new StubHandler(responder));
    return await UpdateChecker.CheckWithClientAsync(client, currentVersion, CancellationToken.None);
}

// Branding & release flag checks for v0.1.0
Check(AppBranding.DefaultVersion == "0.1.0", "AppBranding.DefaultVersion should be 0.1.0.");
Check(AppBranding.EnableGitHubUpdateChecks, "EnableGitHubUpdateChecks should be true for v0.1.0.");
Check(UpdateChecker.IsReleaseBuild, "UpdateChecker.IsReleaseBuild should be true.");
Check(AppBranding.AppName == "iCasting", "AppBranding.AppName should be iCasting.");
Check(AppBranding.ExecutableName == "iCasting.exe", "AppBranding.ExecutableName should be iCasting.exe.");
Check(AppBranding.Repository == "xiaomi-ops710/iCasting", "AppBranding.Repository should be xiaomi-ops710/iCasting.");
Check(AppBranding.BonjourDirectDownloadUrl.StartsWith("https://download.info.apple.com/", StringComparison.Ordinal),
    "BonjourDirectDownloadUrl should point to Apple HTTPS server.");

// Diagnostic masking tests
string masked = DiagnosticTextMasker.Mask(
    @"User C:\Users\TestUser\AppData\Local\iCasting connected from My-iPhone (192.168.1.42) deviceID=AA:BB:CC:DD:EE:FF fp=0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef SSID=MyHomeWifi pin=4821",
    ["MyHomeWifi", "My-iPhone"]);
Check(!masked.Contains("TestUser", StringComparison.OrdinalIgnoreCase), "User name in path was not masked.");
Check(!masked.Contains("192.168.1.42", StringComparison.Ordinal), "IPv4 was not masked.");
Check(!masked.Contains("AA:BB:CC:DD:EE:FF", StringComparison.OrdinalIgnoreCase), "Device ID MAC was not masked.");
Check(!masked.Contains("0123456789abcdef", StringComparison.OrdinalIgnoreCase), "Fingerprint was not masked.");
Check(!masked.Contains("MyHomeWifi", StringComparison.OrdinalIgnoreCase), "SSID token was not masked.");
Check(!masked.Contains("My-iPhone", StringComparison.OrdinalIgnoreCase), "Device name token was not masked.");
Check(!masked.Contains("4821", StringComparison.Ordinal), "PIN was not masked.");
Check(DiagnosticTextMasker.MaskIpv4Structured("192.168.10.25") == "192.168.*.*", "Private IPv4 structured mask failed.");

// AudioProgressHelper validation tests
AudioProgressState? validProgress = AudioProgressHelper.TryParse(1000, 1000 + 44100 * 30, 1000 + 44100 * 180, 44100);
Check(validProgress is { ElapsedSeconds: >= 29.9 and <= 30.1, DurationSeconds: >= 179.9 and <= 180.1 },
    "Valid audio progress failed.");
Check(AudioProgressHelper.TryParse(0, 0, 0, 44100) == null, "All-zero progress should be ignored.");
Check(AudioProgressHelper.TryParse(5000, 5000, 5000, 44100) == null, "end == start should be ignored.");
Check(AudioProgressHelper.TryParse(5000, 4000, 1000, 44100) == null, "end < start wrap should be ignored.");
Check(AudioProgressHelper.TryParse(5000, 100, 5000 + 44100 * 10, 44100) == null, "curr < start wrap should be ignored.");
Check(AudioProgressHelper.FormatTime(75) == "1:15", "FormatTime failed for mm:ss.");
Check(AudioProgressHelper.FormatTime(3661) == "1:01:01", "FormatTime failed for h:mm:ss.");

// ShortcutBindingCatalog unit tests
ShortcutBindingCatalog shortcuts = new();
Check(shortcuts.TryMatch(0x48, false, false, false, out ShortcutActionId act) && act == ShortcutActionId.ToggleSidebar,
    "Default H shortcut mismatch.");
Check(shortcuts.TryMatch(0x48, true, true, false, out act) && act == ShortcutActionId.TogglePrivacy,
    "Default Ctrl+Shift+H shortcut mismatch.");
Check(shortcuts.TryMatch(0x53, true, false, false, out act) && act == ShortcutActionId.SaveScreenshot,
    "Default Ctrl+S shortcut mismatch.");
Check(shortcuts.TryMatch(0x4B, false, false, false, out act) && act == ShortcutActionId.ToggleFreeze,
    "Default K shortcut mismatch.");
Check(shortcuts.TryMatch(0x70, false, false, false, out act) && act == ShortcutActionId.ToggleStats,
    "Default F1 shortcut mismatch.");
Check(shortcuts.Get(ShortcutActionId.SaveScreenshot).FormatDisplay() == "Ctrl + S", "Shortcut formatting failed.");
Check(shortcuts.Get(ShortcutActionId.FitVideo).FormatDisplay() == "未割り当て", "Empty shortcut formatting failed.");
Check(shortcuts.FindConflict(new ShortcutChord(0x52, false, false, false), ShortcutActionId.FitVideo) == ShortcutActionId.Rotate,
    "Conflict detection failed.");
shortcuts.Set(ShortcutActionId.FitVideo, new ShortcutChord(0x47, true, false, false)); // Ctrl+G
string scJson = shortcuts.SerializeJson();
ShortcutBindingCatalog reloaded = new();
reloaded.LoadFromJson(scJson);
Check(reloaded.Get(ShortcutActionId.FitVideo) == new ShortcutChord(0x47, true, false, false),
    "Shortcut JSON round-trip failed.");

// v0.1.0 tag comparison tests
Version v010 = new(0, 1, 0);
Check(Release("v0.1.1", current: v010) is { Tag: "v0.1.1", Notes: "Test notes" }, "v0.1.1 should update from v0.1.0.");
Check(Release("v0.2.0", current: v010) is { Tag: "v0.2.0" }, "v0.2.0 should update from v0.1.0.");
Check(Release("v0.1.0", current: v010) == null, "v0.1.0 should be up to date.");
Check(Release("v0.0.9", current: v010) == null, "v0.0.9 should not downgrade from v0.1.0.");
Reject(() => Release("v0.1.1-beta.1", current: v010));
Reject(() => Release("v0.1.1", prerelease: true, current: v010));
Reject(() => Release("v0.1.1", page: "https://example.org/releases/tag/v0.1.1", current: v010));
Reject(() => Release("v0.1.1", page: "https://github.com/xenos1337/AirPlayServer/releases/tag/v0.1.1", current: v010));
Reject(() => Release("v0.1.1/../other", current: v010));
Reject(() => Release("v0.1.1.1", current: v010));

// Existing release parsing checks
Check(Release("v60000.0.1") is { Tag: "v60000.0.1", Notes: "Test notes" }, "Missing update.");
Check(UpdateChecker.ParseRelease(JsonSerializer.Serialize(new
{
    tag_name = "v60000.0.1",
    draft = false,
    prerelease = false,
    html_url = $"{AppBranding.ReleasesUrl}/tag/v60000.0.1",
})) is { Notes: "" }, "A release without notes should still be valid.");

string generated = "**Installer:** details\n## What's Changed\r\n" +
    $"* Fix UI in https://github.com/{AppBranding.Repository}/pull/42\n**Full Changelog**: url";
Check(Release("v60000.0.1", body: generated)?.Notes == "• Fix UI #42", "Changelog hidden by header text.");
Check(Release("v60000.0.0") == null && Release("v1.0.0") == null, "Offered a downgrade.");

// HTTP error & silent auto-check tests
UpdateCheckResult resOk = await CheckWithStub(() =>
    new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(ReleaseJson("v0.1.1", body: "Release note"), Encoding.UTF8, "application/json"),
    }, v010);
Check(resOk.Status == UpdateCheckStatus.UpdateAvailable && resOk.Update?.Tag == "v0.1.1", "HTTP 200 update check failed.");
Check(resOk.FormatStatusMessage(manual: false, v010).Contains("v0.1.1", StringComparison.Ordinal), "Auto message should show available version.");

UpdateCheckResult resSame = await CheckWithStub(() =>
    new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(ReleaseJson("v0.1.0"), Encoding.UTF8, "application/json"),
    }, v010);
Check(resSame.Status == UpdateCheckStatus.UpToDate, "HTTP 200 same version check failed.");
Check(resSame.FormatStatusMessage(manual: false, v010) == "", "Auto up-to-date message should be empty.");
Check(resSame.FormatStatusMessage(manual: true, v010).Contains("最新バージョン", StringComparison.Ordinal), "Manual up-to-date message missing.");

UpdateCheckResult res404 = await CheckWithStub(() => new HttpResponseMessage(HttpStatusCode.NotFound), v010);
Check(res404.Status == UpdateCheckStatus.NotFound, "HTTP 404 status mismatch.");
Check(res404.FormatStatusMessage(manual: false, v010) == "", "Auto 404 should be silent.");
Check(res404.FormatStatusMessage(manual: true, v010).Contains("見つかりませんでした", StringComparison.Ordinal), "Manual 404 message missing.");

UpdateCheckResult res403 = await CheckWithStub(() => new HttpResponseMessage(HttpStatusCode.Forbidden), v010);
Check(res403.Status == UpdateCheckStatus.RateLimited, "HTTP 403 status mismatch.");
Check(res403.FormatStatusMessage(manual: false, v010) == "", "Auto 403 should be silent.");
Check(res403.FormatStatusMessage(manual: true, v010).Contains("上限", StringComparison.Ordinal), "Manual 403 message missing.");

UpdateCheckResult resOffline = await CheckWithStub(() => throw new HttpRequestException("offline"), v010);
Check(resOffline.Status == UpdateCheckStatus.NetworkError, "Offline status mismatch.");
Check(resOffline.FormatStatusMessage(manual: false, v010) == "", "Auto offline should be silent.");
Check(resOffline.FormatStatusMessage(manual: true, v010).Contains("接続", StringComparison.Ordinal), "Manual offline message missing.");

UpdateCheckResult resBadJson = await CheckWithStub(() =>
    new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent("{not-json", Encoding.UTF8, "application/json"),
    }, v010);
Check(resBadJson.Status == UpdateCheckStatus.InvalidData, "Invalid JSON status mismatch.");
Check(resBadJson.FormatStatusMessage(manual: false, v010) == "", "Auto invalid JSON should be silent.");
Check(resBadJson.FormatStatusMessage(manual: true, v010).Contains("読み取り", StringComparison.Ordinal), "Manual invalid JSON message missing.");

// Bonjour signer policy & unsigned file rejection tests
Check(BonjourInstaller.IsTrustedAppleSigner(
    "Apple Inc.",
    "CN=Apple Inc., OU=Digital ID Class 3, O=Apple Inc., L=Cupertino, S=California, C=US"),
    "Valid Apple Inc. signer was rejected.");
Check(!BonjourInstaller.IsTrustedAppleSigner("Apple Inc. Fake", "CN=Apple Inc. Fake, O=Apple Inc. Fake"),
    "Spoofed Apple signer was accepted.");
Check(!BonjourInstaller.IsTrustedAppleSigner("Apple Inc.", "CN=Apple Inc., O=Evil Corp."),
    "Mismatched organization was accepted.");
Check(!BonjourInstaller.IsTrustedAppleSigner(null, null), "Null signer was accepted.");

string unsignedTemp = Path.Combine(Path.GetTempPath(), $"icasting_unsigned_{Guid.NewGuid():N}.exe");
try
{
    File.WriteAllBytes(unsignedTemp, Encoding.ASCII.GetBytes("MZ-not-signed"));
    Check(!BonjourInstaller.VerifyAppleAuthenticode(unsignedTemp, out _),
        "Unsigned file passed Authenticode verification.");
}
finally
{
    if (File.Exists(unsignedTemp)) File.Delete(unsignedTemp);
}

Console.WriteLine("All UpdateChecker and BonjourInstaller tests passed.");
return 0;

internal sealed class StubHandler(Func<HttpResponseMessage> responder) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(responder());
}
