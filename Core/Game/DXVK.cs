using System.IO;
using System.Net.Http;
using System.Text;
using DXVKManager.Core.Archive;

namespace DXVKManager.Core.Game;

/// <summary>
/// Installs DXVK's Direct3D 9 wrapper into the Left 4 Dead 2 folder. The game is 32-bit, so only
/// the x32 <c>d3d9.dll</c> from the release archive is used, next to a small <c>dxvk.conf</c>.
/// The archive comes from the newest published release of the selected <see cref="DXVKVariant"/>,
/// falling back to that variant's pinned version.
/// </summary>
public sealed class DXVKInstaller
{
    /// <summary>The upstream release used when the GitHub API cannot be reached.</summary>
    public const string Version = "3.2.1";

    public const string DllFileName = "d3d9.dll";

    public const string ConfFileName = "dxvk.conf";

    /// <summary>The 32-bit wrapper inside the release archive.</summary>
    public const string ArchiveMember = "x32/d3d9.dll";

    /// <summary>Download chunk size; also the buffer used when copying the archive to disk.</summary>
    internal const int ChunkSize = 64 * 1024;

    /// <summary>How long a single chunk may take before the download is treated as stalled.</summary>
    internal static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Side-car file recording the version the wrapper came from, so installs never downgrade.</summary>
    public const string VersionFileName = "dxvk.version";

    /// <summary>
    /// Overall download budget. Generous enough for an ~18 MB archive on a slow
    /// link; the per-chunk <see cref="ReadTimeout"/> still catches a genuine stall.
    /// </summary>
    internal static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(15);

    private static readonly HttpClient Http = new()
    {
        Timeout = DownloadTimeout,
    };

    private readonly Func<Stream>? archive;
    private readonly string version;
    private readonly DXVKReleaseResolver releases;
    private readonly Action<string>? log;

    public DXVKInstaller(
        Func<Stream>? archiveFactory = null,
        string? version = null,
        DXVKReleaseResolver? releases = null,
        Action<string>? log = null)
    {
        archive = archiveFactory;
        this.version = string.IsNullOrWhiteSpace(version) ? Version : version!;
        this.releases = releases ?? new DXVKReleaseResolver();
        this.log = log;
    }

    private void Log(string message) => log?.Invoke(message);

    static DXVKInstaller() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("L4D2-DXVK-Manager");

    /// <summary>The DXVK settings every variant writes next to its wrapper.</summary>
    public static IReadOnlyList<string> BaseConfLines { get; } =
    [
        "d3d9.maxFrameLatency = 1",
        "dxvk.enableNvLowLatency2 = True",
        "d3d9.adapterGroups = True",
    ];

    /// <summary>The configuration written next to the upstream wrapper.</summary>
    public static IReadOnlyList<string> ConfLines => DXVKVariant.Upstream.ConfLines;

    /// <summary>The configuration written next to <paramref name="variant"/>'s wrapper.</summary>
    public static string ConfText(DXVKVariant? variant) =>
        string.Join(Environment.NewLine, DXVKVariant.FromId(variant?.Id).ConfLines) + Environment.NewLine;

    public static string DownloadUrl(string version) => DXVKVariant.Upstream.DownloadUrl(version);

    /// <summary>The archive the pinned fallback version points at.</summary>
    public string FallbackUrl => DXVKVariant.Upstream.DownloadUrl(version);

    /// <summary>
    /// Reports whether the wrapper and its configuration are already in the game folder, together
    /// with the version and variant recorded by the last install.
    /// </summary>
    public static DXVKState Inspect(string gameDirectory) => new(
        File.Exists(DllPath(gameDirectory)),
        File.Exists(ConfPath(gameDirectory)),
        DllPath(gameDirectory),
        ConfPath(gameDirectory),
        ReadInstalledVersion(gameDirectory),
        ReadInstalledVariant(gameDirectory));

    public static string DllPath(string gameDirectory) => Path.Combine(gameDirectory, DllFileName);

    public static string ConfPath(string gameDirectory) => Path.Combine(gameDirectory, ConfFileName);

    /// <summary>
    /// Downloads the newest release archive of <paramref name="variant"/>, extracts the 32-bit
    /// wrapper and writes the configuration. An already installed wrapper is never downgraded within
    /// its own variant; switching variant is always allowed because the two are not comparable.
    /// The release lookup and the archive download are awaited, and
    /// <paramref name="cancellationToken"/> aborts an in-flight download.
    /// </summary>
    public async Task<DXVKResult> InstallAsync(
        string gameDirectory,
        DXVKVariant? variant = null,
        IProgress<PatchProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(gameDirectory))
        {
            return new DXVKResult(false, $"Game folder not found: {gameDirectory}");
        }

        if (!File.Exists(Path.Combine(gameDirectory, "left4dead2.exe")))
        {
            Log($"dxvk install skipped: left4dead2.exe missing in {gameDirectory}");
            return new DXVKResult(false, "left4dead2.exe is missing from the game folder.");
        }

        DXVKVariant selected = variant ?? DXVKVariant.Upstream;
        Log($"dxvk install start: target {gameDirectory}, variant {selected.Id}");
        DXVKReleaseInfo release = await ResolveReleaseAsync(selected, cancellationToken).ConfigureAwait(false);
        Log($"dxvk release resolved: v{release.Version} from {release.Source} ({release.ArchiveUrl})");
        string installed = ReadInstalledVersion(gameDirectory);
        bool sameVariant = string.Equals(ReadInstalledVariant(gameDirectory), selected.Id, StringComparison.OrdinalIgnoreCase);
        if (sameVariant && DXVKVersion.TryParse(installed, out _) && !DXVKVersion.IsNewer(release.Version, installed))
        {
            Log($"dxvk install skipped: v{installed} already installed, v{release.Version} is not newer");
            return new DXVKResult(
                true,
                $"DXVK {installed} is already installed; {release.Version} is not newer. Nothing to do.");
        }

        string temp = Path.Combine(Path.GetTempPath(), "laa-dxvk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            Log($"dxvk download start: {release.ArchiveUrl}");
            string extracted;
            await using (Stream archiveStream = await OpenArchiveAsync(temp, release, selected, progress, cancellationToken).ConfigureAwait(false))
            {
                string? member = await Task.Run(() => ExtractMember(archiveStream, selected, release, temp), cancellationToken)
                    .ConfigureAwait(false);
                if (member is null)
                {
                    Log($"dxvk extract failed: {release.ArchiveUrl} has no {selected.ArchiveMember}");
                    return new DXVKResult(false, $"{release.ArchiveUrl} does not contain {selected.ArchiveMember}.");
                }

                extracted = member;
                Log($"dxvk extracted: {member}");
            }

            File.Copy(extracted, DllPath(gameDirectory), overwrite: true);
            await File.WriteAllTextAsync(ConfPath(gameDirectory), ConfText(selected), new UTF8Encoding(false), cancellationToken)
                .ConfigureAwait(false);
            await File.WriteAllTextAsync(VersionPath(gameDirectory), MarkerText(release.Version, selected), new UTF8Encoding(false), cancellationToken)
                .ConfigureAwait(false);
            Log(
                $"dxvk installed {selected.Id} v{release.Version}: {DllPath(gameDirectory)}, {ConfPath(gameDirectory)}, " +
                $"{VersionPath(gameDirectory)}");
            return new DXVKResult(
                true,
                $"Installed {selected.DisplayName} {release.Version} ({DllFileName} + {ConfFileName}) from the {release.Source}.");
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or InvalidDataException or EndOfStreamException)
        {
            Log($"dxvk install failed: {exception.Message}");
            return new DXVKResult(false, exception.Message);
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }

    /// <summary>
    /// Uses the newest published release of <paramref name="variant"/>, falling back to its pinned
    /// version when the GitHub API cannot be reached. The fallback is surfaced through
    /// <see cref="DXVKReleaseInfo.Source"/> so the install message can say which release was used.
    /// </summary>
    internal async Task<DXVKReleaseInfo> ResolveReleaseAsync(
        DXVKVariant? variant = null,
        CancellationToken cancellationToken = default)
    {
        DXVKVariant selected = variant ?? DXVKVariant.Upstream;
        DXVKReleaseInfo? latest = await releases.TryLatestAsync(selected, cancellationToken).ConfigureAwait(false);
        return latest is not null
            ? latest
            : new DXVKReleaseInfo(
                selected.PinnedVersion,
                selected.DownloadUrl(selected.PinnedVersion),
                $"pinned fallback release v{selected.PinnedVersion}");
    }

    /// <summary>
    /// Compares the newest published release of <paramref name="variant"/> with the wrapper recorded
    /// in <paramref name="gameDirectory"/>. An update is available when DXVK is missing, when the
    /// installed wrapper is a different variant (a switch, never a downgrade), or when the newest
    /// release is newer than the installed version of the same variant.
    /// </summary>
    public async Task<DXVKUpdateState> CheckUpdateAsync(
        string gameDirectory,
        DXVKVariant? variant = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(gameDirectory))
        {
            return new DXVKUpdateState(
                false, string.Empty, null, false, DXVKVariant.Upstream, string.Empty,
                $"Game folder not found: {gameDirectory}");
        }

        DXVKVariant selected = variant ?? DXVKVariant.Upstream;
        string installed = ReadInstalledVersion(gameDirectory);
        string installedVariant = ReadInstalledVariant(gameDirectory);
        DXVKReleaseInfo release = await ResolveReleaseAsync(selected, cancellationToken).ConfigureAwait(false);
        Log(
            $"dxvk update check: installed {installedVariant} v{(installed.Length > 0 ? installed : "unknown")}, " +
            $"newest {selected.Id} v{release.Version}");

        if (!File.Exists(DllPath(gameDirectory)))
        {
            return new DXVKUpdateState(false, installed, release.Version, true, selected, installedVariant,
                $"DXVK is not installed; {selected.DisplayName} v{release.Version} is available.");
        }

        if (!string.Equals(installedVariant, selected.Id, StringComparison.OrdinalIgnoreCase))
        {
            DXVKVariant current = DXVKVariant.FromId(installedVariant);
            return new DXVKUpdateState(
                true, installed, release.Version, true, selected, installedVariant,
                $"Installed {current.DisplayName} v{installed}; installing {selected.DisplayName} " +
                $"v{release.Version} switches the wrapper.");
        }

        bool newer = DXVKVersion.IsNewer(release.Version, installed);
        string message = newer
            ? $"DXVK v{release.Version} is newer than the installed v{(installed.Length > 0 ? installed : "unknown")}."
            : $"DXVK v{(installed.Length > 0 ? installed : release.Version)} is the newest available (v{release.Version}).";
        return new DXVKUpdateState(true, installed, release.Version, newer, selected, installedVariant, message);
    }

    /// <summary>Where the installed version marker lives; absent for wrappers installed by hand.</summary>
    public static string VersionPath(string gameDirectory) => Path.Combine(gameDirectory, VersionFileName);

    /// <summary>
    /// The marker contents: the version on the first line, and the variant on a second line for
    /// every variant but upstream, whose marker has always held the bare version.
    /// </summary>
    internal static string MarkerText(string version, DXVKVariant variant) =>
        variant.Id == DXVKVariant.Upstream.Id ? version + "\n" : version + "\n" + variant.Id + "\n";

    private static string ReadInstalledVersion(string gameDirectory)
    {
        try
        {
            return File.Exists(VersionPath(gameDirectory))
                ? File.ReadAllLines(VersionPath(gameDirectory)).FirstOrDefault()?.Trim() ?? string.Empty
                : string.Empty;
        }
        catch (IOException)
        {
            // An unreadable marker simply means the version is unknown.
            return string.Empty;
        }
    }

    /// <summary>
    /// Reads the variant recorded by the last install. Markers written before variants existed hold
    /// only a version, which means upstream.
    /// </summary>
    private static string ReadInstalledVariant(string gameDirectory)
    {
        try
        {
            string[] lines = File.Exists(VersionPath(gameDirectory))
                ? File.ReadAllLines(VersionPath(gameDirectory))
                : [];
            return lines.Length > 1 ? lines[1].Trim() : DXVKVariant.Upstream.Id;
        }
        catch (IOException)
        {
            return DXVKVariant.Upstream.Id;
        }
    }

    /// <summary>Deletes the wrapper, its configuration and the version marker from the game folder.</summary>
    public static DXVKResult Remove(string gameDirectory, Action<string>? log = null)
    {
        string installed = ReadInstalledVersion(gameDirectory);
        List<string> removed = [];
        foreach (string path in new[] { DllPath(gameDirectory), ConfPath(gameDirectory), VersionPath(gameDirectory) })
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                File.Delete(path);
                removed.Add(Path.GetFileName(path));
            }
            catch (IOException exception)
            {
                log?.Invoke($"dxvk remove failed for {path}: {exception.Message}");
                return new DXVKResult(false, $"Could not delete {Path.GetFileName(path)}: {exception.Message}");
            }
        }

        log?.Invoke(
            removed.Count == 0
                ? $"dxvk remove: nothing to remove in {gameDirectory}"
                : $"dxvk removed v{(installed.Length > 0 ? installed : "unknown")}: {string.Join(", ", removed)}");

        return removed.Count == 0
            ? new DXVKResult(false, "DXVK is not installed.")
            : new DXVKResult(true, $"Removed {string.Join(" and ", removed)}.");
    }

    /// <summary>
    /// Extracts the 32-bit wrapper from the archive stream, using the reader that matches the
    /// variant's packaging.
    /// </summary>
    private static string? ExtractMember(Stream archiveStream, DXVKVariant variant, DXVKReleaseInfo release, string temp) =>
        variant.ArchiveKind == DXVKArchiveKind.Zip
            ? ZipArchive.ExtractMember(archiveStream, variant.ArchiveMember, temp)
            : TarArchive.ExtractMember(archiveStream, variant.ArchiveMember, temp);

    /// <summary>
    /// Opens the release archive as a readable stream. Upstream publishes a gzip-compressed tar, which
    /// is decompressed here; the gplasync fork publishes a plain zip, which is read as-is. The network
    /// body is first written to <paramref name="temp"/> so the response can be disposed safely and the
    /// reader never races it.
    /// </summary>
    private async Task<Stream> OpenArchiveAsync(
        string temp,
        DXVKReleaseInfo release,
        DXVKVariant variant,
        IProgress<PatchProgress>? progress,
        CancellationToken cancellationToken)
    {
        string extension = variant.ArchiveKind == DXVKArchiveKind.Zip ? ".zip" : ".tar.gz";
        Stream source = archive is not null
            ? archive()
            : File.OpenRead(
                await DownloadAsync(
                    Path.Combine(temp, "dxvk-" + release.Version + extension),
                    release.ArchiveUrl,
                    progress,
                    Log,
                    cancellationToken).ConfigureAwait(false));

        return variant.ArchiveKind == DXVKArchiveKind.Zip ? source : Decompress(source);
    }

    /// <summary>
    /// Downloads the release archive into <paramref name="path"/>, copying it in chunks and reporting
    /// the bytes received after every chunk. <paramref name="cancellationToken"/> cancels both the
    /// request and the copy.
    /// </summary>
    private static async Task<string> DownloadAsync(
        string path,
        string releaseUrl,
        IProgress<PatchProgress>? progress,
        Action<string>? log,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await Http
            .GetAsync(releaseUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        return await WriteToDiskAsync(response, path, releaseUrl, progress, log, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> WriteToDiskAsync(
        HttpResponseMessage response,
        string path,
        string releaseUrl,
        IProgress<PatchProgress>? progress,
        Action<string>? log,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            log?.Invoke($"dxvk download failed: HTTP {(int)response.StatusCode} for {releaseUrl}");
            throw new HttpRequestException($"Download failed with HTTP {(int)response.StatusCode}: {releaseUrl}");
        }

        long total = response.Content.Headers.ContentLength ?? -1;
        log?.Invoke($"dxvk download: {Format(total)} expected from {releaseUrl}");
        try
        {
            await using Stream body = response.Content.ReadAsStream(CancellationToken.None);
            await using FileStream file = new(path, FileMode.Create, FileAccess.Write, FileShare.None, ChunkSize);
            long copied = await CopyWithProgressAsync(body, file, total, progress, null, cancellationToken).ConfigureAwait(false);
            log?.Invoke($"dxvk download complete: {Format(copied)} written to {path}");
        }
        catch
        {
            TryDeleteFile(path);
            throw;
        }

        return path;
    }

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="destination"/> in <see cref="ChunkSize"/>
    /// chunks, reporting downloaded bytes after each chunk and failing when a chunk does not arrive.
    /// Each chunk is awaited rather than blocked on, and <paramref name="cancellationToken"/> aborts
    /// the copy from the caller.
    /// </summary>
    internal static async Task<long> CopyWithProgressAsync(
        Stream source,
        Stream destination,
        long total,
        IProgress<PatchProgress>? progress,
        TimeSpan? readTimeout = null,
        CancellationToken cancellationToken = default)
    {
        byte[] buffer = new byte[ChunkSize];
        long copied = 0;
        int read;
        while ((read = await ReadChunkAsync(source, buffer, readTimeout ?? ReadTimeout, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            copied += read;
            progress?.Report(Report(copied, total));
        }

        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        return copied;
    }

    /// <summary>
    /// Reads one chunk, aborting with a clear message when the server stops sending data. A
    /// cancellation requested by the caller is passed through untouched instead.
    /// </summary>
    private static async Task<int> ReadChunkAsync(
        Stream source,
        byte[] buffer,
        TimeSpan readTimeout,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = new(readTimeout);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            return await source.ReadAsync(buffer.AsMemory(), linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw Stall(readTimeout);
        }
    }

    private static IOException Stall(TimeSpan readTimeout) =>
        new(
            $"The DXVK download stalled: no data arrived for {readTimeout.TotalSeconds:0} seconds. " +
            "Check the network connection or a proxy, then try again.");

    private static PatchProgress Report(long copied, long total) =>
        new((int)Math.Min(copied, int.MaxValue), total <= 0 ? 0 : (int)Math.Min(total, int.MaxValue), string.Empty, "Downloading DXVK")
        {
            Label = total <= 0
                ? Format(copied)
                : $"{Format(copied)} / {Format(total)} ({copied * 100 / total}%)",
        };

    private static string Format(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024.0):F1} MB" : $"{Math.Max(bytes, 0) / 1024.0:F0} KB";

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // The temporary download is best effort; the caller still reports the real error.
        }
    }

    private static System.IO.Compression.GZipStream Decompress(Stream compressed)
    {
        try
        {
            return new System.IO.Compression.GZipStream(
                compressed, System.IO.Compression.CompressionMode.Decompress, leaveOpen: false);
        }
        catch
        {
            compressed.Dispose();
            throw;
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temporary directory is harmless.
        }
    }
}

/// <summary>Where the DXVK files live and whether they are present.</summary>
/// <param name="Installed">True when <c>d3d9.dll</c> is in the game folder.</param>
/// <param name="ConfInstalled">True when <c>dxvk.conf</c> is in the game folder.</param>
/// <param name="InstalledVersion">The version recorded by the last install; empty when unknown.</param>
/// <param name="InstalledVariant">The variant recorded by the last install; upstream when unknown.</param>
public sealed record DXVKState(
    bool Installed,
    bool ConfInstalled,
    string DllPath,
    string ConfPath,
    string InstalledVersion,
    string InstalledVariant);

/// <summary>Outcome of an install or remove operation.</summary>
public sealed record DXVKResult(bool Success, string Message);

/// <summary>
/// Result of comparing the installed DXVK wrapper with the newest published release.
/// </summary>
/// <param name="Installed">True when <c>d3d9.dll</c> is in the folder.</param>
/// <param name="InstalledVersion">The version recorded by the last install; empty when unknown.</param>
/// <param name="LatestVersion">The newest release version, or <c>null</c> when the folder is unusable.</param>
/// <param name="UpdateAvailable">True when installing would add, switch, or upgrade the wrapper.</param>
/// <param name="Variant">The variant that was checked.</param>
/// <param name="InstalledVariant">The variant recorded by the last install; upstream when unknown.</param>
/// <param name="Message">A sentence for the log and the DXVK card.</param>
public sealed record DXVKUpdateState(
    bool Installed,
    string InstalledVersion,
    string? LatestVersion,
    bool UpdateAvailable,
    DXVKVariant Variant,
    string InstalledVariant,
    string Message);