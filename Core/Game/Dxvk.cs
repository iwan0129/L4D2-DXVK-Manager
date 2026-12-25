using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using LAAPatcher.Core.Archive;

namespace LAAPatcher.Core.Game;

/// <summary>
/// Installs DXVK's Direct3D 9 wrapper into the Left 4 Dead 2 folder. The game is 32-bit, so only
/// the x32 <c>d3d9.dll</c> from the release archive is used, next to a small <c>dxvk.conf</c>.
/// </summary>
public sealed class DxvkInstaller
{
    public const string Version = "3.2.1";

    public const string DllFileName = "d3d9.dll";

    public const string ConfFileName = "dxvk.conf";

    /// <summary>The 32-bit wrapper inside the release archive.</summary>
    public const string ArchiveMember = "x32/d3d9.dll";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(5),
    };

    private readonly Func<Stream>? archive;
    private readonly string version;

    public DxvkInstaller(Func<Stream>? archiveFactory = null, string? version = null)
    {
        archive = archiveFactory;
        this.version = string.IsNullOrWhiteSpace(version) ? Version : version!;
    }

    static DxvkInstaller() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("L4D2-LAA-Patcher");

    /// <summary>The DXVK configuration written next to the wrapper.</summary>
    public static IReadOnlyList<string> ConfLines { get; } =
    [
        "d3d9.maxFrameLatency = 1",
        "d3d9.textureMemory = 1024",
        "d3d9.forceSwapchainMSAA = 2",
        "dxvk.enableNvLowLatency2 = True",
        "d3d9.adapterGroups = True",
    ];

    public static string ConfText => string.Join(Environment.NewLine, ConfLines) + Environment.NewLine;

    public static string DownloadUrl(string version) =>
        $"https://github.com/doitsujin/dxvk/releases/download/v{version}/dxvk-{version}.tar.gz";

    public string ReleaseUrl => DownloadUrl(version);

    /// <summary>Reports whether the wrapper and its configuration are already in the game folder.</summary>
    public static DxvkState Inspect(string gameDirectory) => new(
        File.Exists(DllPath(gameDirectory)),
        File.Exists(ConfPath(gameDirectory)),
        DllPath(gameDirectory),
        ConfPath(gameDirectory));

    public static string DllPath(string gameDirectory) => Path.Combine(gameDirectory, DllFileName);

    public static string ConfPath(string gameDirectory) => Path.Combine(gameDirectory, ConfFileName);

    /// <summary>Downloads the release archive, extracts the 32-bit wrapper and writes the configuration.</summary>
    public DxvkResult Install(string gameDirectory, IProgress<PatchProgress>? progress = null)
    {
        if (!Directory.Exists(gameDirectory))
        {
            return new DxvkResult(false, $"Game folder not found: {gameDirectory}");
        }

        if (!File.Exists(Path.Combine(gameDirectory, "left4dead2.exe")))
        {
            return new DxvkResult(false, "left4dead2.exe is missing from the game folder.");
        }

        string temp = Path.Combine(Path.GetTempPath(), "laa-dxvk-" + Guid.NewGuid().ToString("N"));
        try
        {
            string extracted;
            using (Stream archiveStream = OpenArchive(progress))
            {
                string? member = TarArchive.ExtractMember(archiveStream, ArchiveMember, temp);
                if (member is null)
                {
                    return new DxvkResult(false, $"{ReleaseUrl} does not contain {ArchiveMember}.");
                }

                extracted = member;
            }

            File.Copy(extracted, DllPath(gameDirectory), overwrite: true);
            File.WriteAllText(ConfPath(gameDirectory), ConfText, new UTF8Encoding(false));
            return new DxvkResult(true, $"Installed DXVK {version} ({DllFileName} + {ConfFileName}).");
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or InvalidDataException or EndOfStreamException)
        {
            return new DxvkResult(false, exception.Message);
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }

    /// <summary>Deletes the wrapper and its configuration from the game folder.</summary>
    public static DxvkResult Remove(string gameDirectory)
    {
        List<string> removed = [];
        foreach (string path in new[] { DllPath(gameDirectory), ConfPath(gameDirectory) })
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
                return new DxvkResult(false, $"Could not delete {Path.GetFileName(path)}: {exception.Message}");
            }
        }

        return removed.Count == 0
            ? new DxvkResult(false, "DXVK is not installed.")
            : new DxvkResult(true, $"Removed {string.Join(" and ", removed)}.");
    }

    /// <summary>Opens the release archive as a decompressed tar stream.</summary>
    private GZipStream OpenArchive(IProgress<PatchProgress>? progress) =>
        Decompress(archive is not null ? archive() : Download(progress));

    private Stream Download(IProgress<PatchProgress>? progress)
    {
        using HttpResponseMessage response = Http.GetAsync(ReleaseUrl, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Download failed with HTTP {(int)response.StatusCode}: {ReleaseUrl}");
        }

        long total = response.Content.Headers.ContentLength ?? -1;
        Stream body = response.Content.ReadAsStream();
        if (progress is null || total <= 0)
        {
            return body;
        }

        return new ProgressStream(body, total, progress);
    }

    /// <summary>
    /// Wraps the download body and reports bytes received against the announced <c>Content-Length</c>.
    /// </summary>
    public sealed class ProgressStream : Stream
    {
        private readonly Stream inner;
        private readonly long total;
        private readonly IProgress<PatchProgress> progress;
        private long read;

        public ProgressStream(Stream inner, long total, IProgress<PatchProgress> progress)
        {
            this.inner = inner;
            this.total = total;
            this.progress = progress;
            progress.Report(Report(0));
        }

        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => total;

        public override long Position
        {
            get => read;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int got = inner.Read(buffer, offset, count);
            if (got > 0)
            {
                read += got;
                progress.Report(Report(read));
            }

            return got;
        }

        public override void Flush() => inner.Flush();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        private PatchProgress Report(long bytes) => new((int)Math.Min(bytes, int.MaxValue), (int)Math.Min(total, int.MaxValue), string.Empty, $"Downloading DXVK {Version}")
        {
            Label = $"{Format(bytes)} / {Format(total)}",
        };

        private static string Format(long bytes) =>
            bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024.0):F1} MB" : $"{Math.Max(bytes, 0) / 1024.0:F0} KB";
    }

    private static GZipStream Decompress(Stream compressed)
    {
        try
        {
            return new GZipStream(compressed, CompressionMode.Decompress, leaveOpen: false);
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
public sealed record DxvkState(bool Installed, bool ConfInstalled, string DllPath, string ConfPath);

/// <summary>Outcome of an install or remove operation.</summary>
public sealed record DxvkResult(bool Success, string Message);