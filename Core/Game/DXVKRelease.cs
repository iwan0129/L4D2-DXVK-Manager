using System.Net.Http;
using System.Net.Http.Headers;

namespace DXVKManager.Core.Game;

/// <summary>
/// Resolves the DXVK release the installer downloads for a <see cref="DXVKVariant"/>. The newest
/// published release is preferred; when the GitHub API cannot be reached the variant's pinned
/// version is used.
/// </summary>
public sealed class DXVKReleaseResolver
{
    private static readonly HttpClient Http = CreateHttp();

    private readonly Func<string>? jsonFactory;
    private readonly Action<string>? log;
    private readonly DXVKVariant variant;

    public DXVKReleaseResolver(Func<string>? jsonFactory = null, Action<string>? log = null, DXVKVariant? variant = null)
    {
        this.jsonFactory = jsonFactory;
        this.log = log;
        this.variant = variant ?? DXVKVariant.Upstream;
    }

    /// <summary>The variant this resolver defaults to when none is passed to <see cref="TryLatest"/>.</summary>
    public DXVKVariant Variant => variant;

    private static HttpClient CreateHttp()
    {
        HttpClient client = new() { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("L4D2-DXVK-Manager", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    /// <summary>
    /// Fetches the newest release for <paramref name="variant"/>, defaulting to the resolver's own.
    /// Returns <c>null</c> when the request fails or the payload carries no usable tag or asset, so
    /// the caller can fall back to the pinned version.
    /// </summary>
    public DXVKReleaseInfo? TryLatest(DXVKVariant? variant = null)
    {
        DXVKVariant selected = variant ?? this.variant;
        try
        {
            string json = jsonFactory is not null ? jsonFactory() : Get(selected.LatestReleaseUrl);
            DXVKReleaseInfo? release = Parse(json, selected);
            if (release is null)
            {
                log?.Invoke($"dxvk release lookup: {selected.LatestReleaseUrl} returned no usable release");
            }
            else
            {
                log?.Invoke($"dxvk release lookup: newest {selected.Id} is v{release.Version} ({release.ArchiveUrl})");
            }

            return release;
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException or OperationCanceledException
                or System.Text.Json.JsonException or NotSupportedException or InvalidOperationException)
        {
            log?.Invoke($"dxvk release lookup failed: {exception.Message}; using the pinned fallback");
            return null;
        }
    }

    /// <summary>
    /// Reads the release out of a GitHub releases payload, using <paramref name="variant"/> to pick
    /// the tag shape and the archive.
    /// </summary>
    internal static DXVKReleaseInfo? Parse(string json, DXVKVariant? variant = null) =>
        (variant ?? DXVKVariant.Upstream).ParseRelease(json);

    /// <summary>Reads the version out of a release tag, using the variant's tag shape.</summary>
    internal static string VersionFromTag(string? tag, DXVKVariant? variant = null) =>
        (variant ?? DXVKVariant.Upstream).VersionFromTag(tag);

    private static string Get(string url) => Http.GetStringAsync(url).GetAwaiter().GetResult();
}

/// <summary>A resolved DXVK release: the version to install and the archive to download.</summary>
/// <param name="Version">The release version without any tag prefix or build number.</param>
/// <param name="ArchiveUrl">The archive asset holding the 32-bit wrapper.</param>
/// <param name="Source">Where the release came from, for the install message.</param>
public sealed record DXVKReleaseInfo(string Version, string ArchiveUrl, string Source);