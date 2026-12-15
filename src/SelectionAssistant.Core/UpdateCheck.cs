using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SelectionAssistant.Core;

/// <summary>The newest published release on GitHub.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string PageUrl);

/// <summary>
/// Backs the 检查更新 button in settings. Nothing here runs on its own: no background checks, popups or badges,
/// the app only asks GitHub when the user clicks.
/// </summary>
public static class UpdateCheck
{
    public const string LatestApi = "https://api.github.com/repos/1685901916/shiju/releases/latest";
    public const string ReleasesPage = "https://github.com/1685901916/shiju/releases/latest";

    /// <summary>"v0.3.1", "0.4" or "v1.0.0-beta" as major.minor.patch; null when the tag is not a version.</summary>
    public static Version? ParseVersion(string? tag)
    {
        var text = (tag ?? "").Trim().TrimStart('v', 'V');
        var cut = text.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) text = text[..cut];
        if (!text.Contains('.')) text += ".0";
        return Version.TryParse(text, out var version) ? Normalize(version) : null;
    }

    /// <summary>Major.minor.patch only, so the assembly's 0.3.1.0 equals the tag v0.3.1.</summary>
    public static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

    public static bool IsNewer(ReleaseInfo latest, Version current) => latest.Version > Normalize(current);

    /// <summary>Reads GitHub's "latest release" answer. The page link is only used when it points at GitHub.</summary>
    public static ReleaseInfo Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagValue) && tagValue.ValueKind == JsonValueKind.String ? tagValue.GetString()! : "";
        var version = ParseVersion(tag) ?? throw new InvalidDataException("发布页上没有可识别的版本号。");
        var page = root.TryGetProperty("html_url", out var url) && url.ValueKind == JsonValueKind.String
            && url.GetString() is { } link && link.StartsWith("https://github.com/1685901916/shiju/", StringComparison.Ordinal) ? link : ReleasesPage;
        return new ReleaseInfo(version, tag.Trim(), page);
    }

    public static async Task<ReleaseInfo> LatestAsync(HttpClient http, CancellationToken token = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestApi);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Shiju", "1"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await http.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(token));
    }
}
