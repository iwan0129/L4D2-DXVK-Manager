using System.Text.Json;

namespace DXVKManager.Core.Game;

/// <summary>How a variant's release archive is packaged.</summary>
public enum DXVKArchiveKind
{
    /// <summary>A gzip-compressed tar stream, as published by upstream DXVK.</summary>
    TarGz,

    /// <summary>A plain zip archive, as published by the gplasync fork.</summary>
    Zip,
}

/// <summary>
/// One of the DXVK builds the installer can put in the game folder. Everything that differs between
/// upstream DXVK and the gplasync fork - repository, pinned fallback, archive packaging, release tag
/// shape and asset naming - lives here so the install flow stays shared.
/// </summary>
public sealed record DXVKVariant(
    string Id,
    string DisplayName,
    string Repository,
    string PinnedVersion,
    DXVKArchiveKind ArchiveKind,
    string ArchiveMember,
    string TagPrefix)
{
    /// <summary>The upstream <c>doitsujin/dxvk</c> wrapper, the historical default.</summary>
    public static DXVKVariant Upstream { get; } = new(
        "upstream",
        "Upstream DXVK",
        "doitsujin/dxvk",
        DXVKInstaller.Version,
        DXVKArchiveKind.TarGz,
        "x32/d3d9.dll",
        "v");

    /// <summary>
    /// The gplasync fork published as <c>Digger1955/dxvk-all</c>. It enables
    /// <c>dxvk.enableAsync</c> itself, so the shipped configuration needs no async key.
    /// </summary>
    public static DXVKVariant GplAsync { get; } = new(
        "gplasync",
        "DXVK-ALL (gplasync)",
        "Digger1955/dxvk-all",
        "2.6.10",
        DXVKArchiveKind.Zip,
        "x32/d3d9.dll",
        "DXVK-ALL-");

    /// <summary>Every variant the installer offers, in selector order.</summary>
    public static IReadOnlyList<DXVKVariant> All { get; } = [Upstream, GplAsync];

    /// <summary>
    /// Resolves a persisted variant id, falling back to <see cref="Upstream"/> for an empty or
    /// unknown value so settings written before this feature keep working.
    /// </summary>
    public static DXVKVariant FromId(string? id) =>
        All.FirstOrDefault(v => string.Equals(v.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Upstream;

    /// <summary>
    /// The escape hatch the gplasync fork reads in <c>NormalizePresentParameters</c> to keep the
    /// swap chain windowed no matter what the game asks for.
    /// </summary>
    public const string ForceWindowedEnvironmentVariable = "DXVK_FORCE_WINDOWED";

    /// <summary>
    /// Whether the variant needs <see cref="ForceWindowedEnvironmentVariable"/> set to <c>1</c> on
    /// the launched game. The fork restores its window mode when it loses focus, which leaves Left
    /// 4 Dead 2 in exclusive fullscreen with a black screen after an alt-tab; upstream has no such
    /// restore and must keep its own behaviour.
    /// </summary>
    public bool ForcesWindowed => Id == GplAsync.Id;

    /// <summary>GitHub's releases endpoint for this variant's repository; no token is required.</summary>
    public string LatestReleaseUrl => $"https://api.github.com/repos/{Repository}/releases/latest";

    /// <summary>The release tag a version is published under.</summary>
    public string TagFor(string version) =>
        Id == GplAsync.Id ? $"{TagPrefix}{version}-1" : $"{TagPrefix}{version}";

    /// <summary>
    /// The asset holding the wrappers for this version. gplasync names its assets after the build
    /// configuration, so the pinned fallback has to spell that name out.
    /// </summary>
    public string AssetName(string version) =>
        Id == GplAsync.Id
            ? $"DXVK-ALL-MSVC-Windows-SSE4.2-O1_Oi_Ob3-LTCG-INTEL64.{version}-1.zip"
            : $"dxvk-{version}.tar.gz";

    /// <summary>The download URL of the archive for <paramref name="version"/>.</summary>
    public string DownloadUrl(string version) =>
        $"https://github.com/{Repository}/releases/download/{TagFor(version)}/{AssetName(version)}";

    /// <summary>
    /// Reads the release tag out of a GitHub releases payload and picks the archive to download.
    /// Returns <c>null</c> when the payload carries no usable tag or no suitable asset, so the caller
    /// can fall back to the pinned version.
    /// </summary>
    public DXVKReleaseInfo? ParseRelease(string json)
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

        if (Id == Upstream.Id)
        {
            // Upstream publishes exactly one archive per release, named after the version.
            return new DXVKReleaseInfo(version, DownloadUrl(version), "latest release");
        }

        if (!TryAssetUrl(json, out string assetUrl, out string assetName))
        {
            return null;
        }

        return new DXVKReleaseInfo(version, assetUrl, $"latest release ({assetName})");
    }

    /// <summary>
    /// Strips the variant's tag prefix and reads the dotted version that follows. gplasync tags carry
    /// a trailing build number (<c>DXVK-ALL-2.6.10-1</c>) which is not part of the version.
    /// </summary>
    public string VersionFromTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return string.Empty;
        }

        string value = tag!.Trim();
        if (value.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase))
        {
            value = value[TagPrefix.Length..];
        }

        int end = 0;
        while (end < value.Length && (char.IsAsciiDigit(value[end]) || value[end] == '.'))
        {
            end++;
        }

        string version = value[..end];
        return DXVKVersion.TryParse(version, out _) ? version : string.Empty;
    }

    /// <summary>
    /// Finds the best archive in a gplasync releases payload. Only Windows zip assets qualify, MSVC
    /// builds are preferred over GCC, SSE4.2 over SSE2, and the <c>INTEL64</c> build - which carries
    /// both x86 and x64 - over the rest. <c>AMD64</c>-only assets are rejected because they hold no
    /// 32-bit wrapper.
    /// </summary>
    internal static bool TryAssetUrl(string json, out string url, out string name)
    {
        url = string.Empty;
        name = string.Empty;
        int best = -1;
        using JsonDocument document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (JsonElement asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object
                || !asset.TryGetProperty("name", out JsonElement nameElement)
                || nameElement.ValueKind != JsonValueKind.String
                || !asset.TryGetProperty("browser_download_url", out JsonElement urlElement)
                || urlElement.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            string candidate = nameElement.GetString() ?? string.Empty;
            int score = AssetScore(candidate);
            if (score > best)
            {
                best = score;
                url = urlElement.GetString() ?? string.Empty;
                name = candidate;
            }
        }

        return best >= 0 && url.Length > 0;
    }

    /// <summary>Ranking used to pick the archive; negative means the asset cannot hold an x32 wrapper.</summary>
    private static int AssetScore(string name)
    {
        if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            || !name.Contains("Windows", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Source.Code", StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        int score = 0;
        score += name.Contains("MSVC", StringComparison.OrdinalIgnoreCase) ? 40 : 0;
        score += name.Contains("SSE4.2", StringComparison.OrdinalIgnoreCase) ? 20 : 0;
        score += name.Contains("SSE2", StringComparison.OrdinalIgnoreCase) ? 5 : 0;
        score += name.Contains("INTEL64", StringComparison.OrdinalIgnoreCase) ? 10 : 0;
        return name.Contains("AMD64", StringComparison.OrdinalIgnoreCase) ? score - 100 : score;
    }
}