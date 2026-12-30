using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AirPlayServer;

internal enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    NotFound,
    RateLimited,
    NetworkError,
    InvalidData,
}

internal sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    UpdateInfo? Update = null,
    string? ErrorDetail = null)
{
    public string FormatStatusMessage(bool manual, Version currentVersion)
    {
        if (!manual)
        {
            return Status == UpdateCheckStatus.UpdateAvailable && Update != null
                ? $"{Update.Tag} が利用可能です"
                : "";
        }

        return Status switch
        {
            UpdateCheckStatus.UpToDate => $"最新バージョン（v{currentVersion}）をお使いです",
            UpdateCheckStatus.UpdateAvailable when Update != null => $"{Update.Tag} が利用可能です",
            UpdateCheckStatus.NotFound => "公開済みのリリースが見つかりませんでした（まだ公開されていない可能性があります）",
            UpdateCheckStatus.RateLimited => "GitHub API のアクセス上限に達しました。しばらくしてから再度お試しください",
            UpdateCheckStatus.NetworkError => "インターネット接続または GitHub への接続を確認できませんでした",
            UpdateCheckStatus.InvalidData => "リリース情報の読み取りに失敗しました。GitHub ページから直接ご確認ください",
            _ => "",
        };
    }
}

internal sealed record UpdateInfo(Version Version, string Notes)
{
    public string Tag => $"v{Version}";
    public string PageUrl => $"{UpdateChecker.Releases}/tag/{Tag}";
}

internal static class UpdateChecker
{
    internal const string Repository = AppBranding.Repository;
    private const string LatestReleaseUrl = AppBranding.LatestReleaseApiUrl;
    internal const string Releases = AppBranding.ReleasesUrl;
    private static readonly HttpClient Client = new() { MaxResponseContentBufferSize = 1024 * 1024 };

    public static Version CurrentVersion { get; } = new(
        Assembly.GetExecutingAssembly().GetName().Version!.ToString(3));

    // AppBranding.EnableGitHubUpdateChecks が false の間は、一切のリクエストを行いません。
    public static bool IsReleaseBuild =>
        AppBranding.EnableGitHubUpdateChecks &&
        CurrentVersion > new Version(0, 0, 0) &&
        RuntimeInformation.ProcessArchitecture == Architecture.X64;

    static UpdateChecker()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppBranding.GitHubRepo}/{CurrentVersion}");
    }

    public static async Task<UpdateInfo?> CheckAsync(CancellationToken cancellation)
    {
        UpdateCheckResult result = await CheckResultAsync(cancellation);
        return result.Status switch
        {
            UpdateCheckStatus.UpdateAvailable => result.Update,
            UpdateCheckStatus.UpToDate => null,
            _ => throw new InvalidDataException(result.ErrorDetail ?? result.Status.ToString()),
        };
    }

    public static Task<UpdateCheckResult> CheckResultAsync(CancellationToken cancellation) =>
        CheckWithClientAsync(Client, CurrentVersion, cancellation);

    internal static async Task<UpdateCheckResult> CheckWithClientAsync(
        HttpClient client, Version currentVersion, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using HttpRequestMessage request = new(HttpMethod.Get, LatestReleaseUrl);
            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(UpdateCheckStatus.NotFound, ErrorDetail: "HTTP 404");
            }
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return new UpdateCheckResult(UpdateCheckStatus.RateLimited, ErrorDetail: $"HTTP {(int)response.StatusCode}");
            }
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(UpdateCheckStatus.NetworkError, ErrorDetail: $"HTTP {(int)response.StatusCode}");
            }

            string json = await response.Content.ReadAsStringAsync(timeout.Token);
            if (json.Length > 1024 * 1024)
            {
                return new UpdateCheckResult(UpdateCheckStatus.InvalidData, ErrorDetail: "Response too large");
            }
            UpdateInfo? update = ParseRelease(json, currentVersion);
            return update != null
                ? new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, update)
                : new UpdateCheckResult(UpdateCheckStatus.UpToDate);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return new UpdateCheckResult(UpdateCheckStatus.NetworkError, ErrorDetail: e.Message);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or System.Collections.Generic.KeyNotFoundException or FormatException or InvalidOperationException)
        {
            return new UpdateCheckResult(UpdateCheckStatus.InvalidData, ErrorDetail: e.Message);
        }
    }

    internal static UpdateInfo? ParseRelease(string json) => ParseRelease(json, CurrentVersion);

    // Only vX.Y.Z tags pointing at this repository's release URL are accepted.
    internal static UpdateInfo? ParseRelease(string json, Version currentVersion)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement release = document.RootElement;
        string tag = release.GetProperty("tag_name").GetString() ?? "";
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() ||
            tag.Length == 0 || !Version.TryParse(tag.AsSpan(1), out Version? version) || version.Build < 0 ||
            version.Revision >= 0 || tag != $"v{version}" ||
            release.GetProperty("html_url").GetString() != $"{Releases}/tag/{tag}")
        {
            throw new InvalidDataException("Unexpected release on GitHub.");
        }
        if (version <= currentVersion)
        {
            return null;
        }
        string notes = release.TryGetProperty("body", out JsonElement body) ? body.GetString()?.Trim() ?? "" : "";
        const string changes = "## What's Changed";
        int heading = notes.IndexOf(changes, StringComparison.Ordinal);
        if (heading >= 0 && (heading == 0 || notes.StartsWith("**", StringComparison.Ordinal)))
        {
            notes = notes[(heading + changes.Length)..].Trim();
            int link = notes.IndexOf("**Full Changelog**:", StringComparison.Ordinal);
            if (link > 0)
            {
                notes = notes[..link].TrimEnd();
            }
            notes = notes.Replace(" in https://github.com/" + Repository + "/pull/", " #")
                .ReplaceLineEndings("\n").Replace("\n* ", "\n\n• ");
            if (notes.StartsWith("* ", StringComparison.Ordinal))
            {
                notes = "• " + notes[2..];
            }
        }
        return new UpdateInfo(version, notes);
    }
}
