using System.Reflection;
using System.Text.Json;

namespace AssetSalad.App.Services;

internal sealed record UpdateInfo(string TagName, Version Version, string ReleaseUrl, string? Notes);

internal static class UpdateCheckService
{
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/sashacode1488/AssetSalad/releases/latest";
    public const string ReleasesPageUrl = "https://github.com/sashacode1488/AssetSalad/releases";

    public static Version CurrentVersion
    {
        get
        {
            var ver = Assembly.GetExecutingAssembly().GetName().Version;
            return ver != null ? new Version(ver.Major, ver.Minor, Math.Max(0, ver.Build)) : new Version(1, 0, 0);
        }
    }

    public static string CurrentVersionDisplay => $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

    public static async Task<(bool UpdateAvailable, UpdateInfo? Info, string? Error)> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"AssetSalad/{CurrentVersion}");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            using var resp = await client.GetAsync(LatestReleaseApiUrl, ct);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
                return (false, null, "No GitHub releases published yet.");
            if (!resp.IsSuccessStatusCode)
                return (false, null, $"GitHub returned HTTP {(int)resp.StatusCode}.");

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? string.Empty) : string.Empty;
            string htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? (urlEl.GetString() ?? ReleasesPageUrl) : ReleasesPageUrl;
            string? body = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() : null;

            string normalized = tag.Trim().TrimStart('v', 'V');
            int dashIdx = normalized.IndexOf('-');
            if (dashIdx > 0)
                normalized = normalized[..dashIdx];

            if (!Version.TryParse(normalized, out var remoteVer))
                return (false, null, $"Could not parse latest release version '{tag}'.");

            var comparableRemote = new Version(remoteVer.Major, remoteVer.Minor, Math.Max(0, remoteVer.Build));
            var info = new UpdateInfo(tag, comparableRemote, htmlUrl, body);
            return (comparableRemote > CurrentVersion, info, null);
        }
        catch (TaskCanceledException)
        {
            return (false, null, "Update check timed out.");
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }
}
