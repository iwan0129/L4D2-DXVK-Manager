using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace DxvkManager.Core.Game;

/// <summary>
/// Resolves the DXVK release the installer downloads. The newest published release is preferred;
/// when the GitHub API cannot be reached the pinned <see cref="DxvkInstaller.Version"/> is used.
/// </summary>
public sealed class DxvkReleaseResolver
{
    /// <summary>GitHub's releases endpoint for the DXVK repository; no token is required.</summary>
    public const string LatestReleaseUrl = "https://api.github.com/repos/doitsujin/dxvk/releases/latest";

    private static readonly HttpClient Http = CreateHttp();

    private readonly Func<string>? jsonFactory;
    private readonly Action<string>? log;

    public DxvkReleaseResolver(Func<string>? jsonFactory = null, Action<string>? log = null)
    {
        this.jsonFactory = jsonFactory;
        this.log = log;
    }

    private static HttpClient CreateHttp()
    {
        HttpClient client = new() { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("L4D2-DXVK-Manager", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    /// <summary>
    /// Fetches the newest release. Returns <c>null</c> when the request fails or the payload carries
    /// no usable tag, so the caller can fall back to the pinned version.
    /// </summary>
    public DxvkReleaseInfo? TryLatest()
    {
        try
        {
            string json = jsonFactory is not null ? jsonFactory() : Get(LatestReleaseUrl);
            DxvkReleaseInfo? release = Parse(json);
            if (release is null)
            {
                log?.Invoke($"dxvk release lookup: {LatestReleaseUrl} returned no usable tag");
            }
            else
            {
                log?.Invoke($"dxvk release lookup: newest is v{release.Version} ({release.ArchiveUrl})");
            }

            return release;
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException or OperationCanceledException
                or JsonException or NotSupportedException or InvalidOperationException)
        {
            log?.Invoke($"dxvk release lookup failed: {exception.Message}; using the pinned fallback");
            return null;
        }
    }

    /// <summary>
    /// Extracts the tag name and the 32-bit archive URL. GitHub names the asset
    /// <c>dxvk-&lt;version&gt;.tar.gz</c> for the version taken from the tag.
    /// </summary>
    internal static DxvkReleaseInfo? Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("tag_name", out JsonElement tag) || tag.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string version = VersionFromTag(tag.GetString());
        if (version.Length == 0)
        {
            return null;
        }

        return new DxvkReleaseInfo(version, DxvkInstaller.DownloadUrl(version), "latest release");
    }

    /// <summary>Strips the leading <c>v</c> from a tag and rejects anything that is not a version.</summary>
    internal static string VersionFromTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return string.Empty;
        }

        string version = tag!.Trim();
        if (version.StartsWith('v') || version.StartsWith('V'))
        {
            version = version[1..];
        }

        return DxvkVersion.TryParse(version, out _) ? version : string.Empty;
    }

    private static string Get(string url) => Http.GetStringAsync(url).GetAwaiter().GetResult();
}

/// <summary>A resolved DXVK release: the version to install and the archive to download.</summary>
/// <param name="Version">The release version without the leading <c>v</c>.</param>
/// <param name="ArchiveUrl">The <c>.tar.gz</c> asset holding the 32-bit wrapper.</param>
/// <param name="Source">Where the release came from, for the install message.</param>
public sealed record DxvkReleaseInfo(string Version, string ArchiveUrl, string Source);