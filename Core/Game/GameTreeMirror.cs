using System.IO;

namespace DXVKManager.Core.Game;

/// <summary>
/// Mirrors the game directory into a staging folder using NTFS hard links, so the staged
/// tree costs directory entries rather than a second copy of several gigabytes of data.
/// Files that need to differ from the originals are replaced with real files by the caller.
/// </summary>
public static class GameTreeMirror
{
    /// <summary>
    /// Recreates <paramref name="destination"/> as a hard-link mirror of <paramref name="source"/>,
    /// skipping the staging folder itself and any patcher artefacts. The directory walk and the
    /// hard-link creation run off the calling thread and stop as soon as
    /// <paramref name="cancellationToken"/> is signalled.
    /// </summary>
    public static async Task BuildAsync(
        string source,
        string destination,
        IEnumerable<string> skipRootEntries,
        IProgress<PatchProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        HashSet<string> skipped = new(skipRootEntries, StringComparer.OrdinalIgnoreCase);
        int total = await CountFilesAsync(source, skipped, cancellationToken).ConfigureAwait(false);
        int completed = 0;

        Report(progress, completed, total, string.Empty, "Mirroring files");

        if (Directory.Exists(destination))
        {
            await Task.Run(() => Directory.Delete(destination, recursive: true), cancellationToken).ConfigureAwait(false);
        }

        Directory.CreateDirectory(destination);
        await Task.Run(
            () => completed = MirrorDirectory(source, destination, skipped, total, ref completed, progress, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    private static Task<int> CountFilesAsync(string source, HashSet<string> skipped, CancellationToken cancellationToken) =>
        Task.Run(() => CountFiles(source, skipped, cancellationToken), cancellationToken);

    private static int CountFiles(string source, HashSet<string> skipped, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(source))
        {
            return 0;
        }

        int count = 0;
        foreach (string directory in Directory.EnumerateDirectories(source, "*", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!skipped.Contains(Path.GetFileName(directory)))
            {
                count += CountFiles(directory, skipped, cancellationToken);
            }
        }

        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!skipped.Contains(Path.GetFileName(file)))
            {
                count++;
            }
        }

        return count;
    }

    private static int MirrorDirectory(
        string source,
        string destination,
        HashSet<string> skipped,
        int total,
        ref int completed,
        IProgress<PatchProgress>? progress,
        CancellationToken cancellationToken)
    {
        foreach (string directory in Directory.EnumerateDirectories(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = Path.GetFileName(directory);
            if (skipped.Contains(name))
            {
                continue;
            }

            string target = Path.Combine(destination, name);
            Directory.CreateDirectory(target);
            completed = MirrorDirectory(directory, target, skipped, total, ref completed, progress, cancellationToken);
        }

        foreach (string file in Directory.EnumerateFiles(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = Path.GetFileName(file);
            if (skipped.Contains(name))
            {
                continue;
            }

            File.CreateHardLink(Path.Combine(destination, name), file);
            completed++;
            Report(progress, completed, total, file, "Mirroring files");
        }

        return completed;
    }

    private static void Report(IProgress<PatchProgress>? progress, int completed, int total, string current, string phase)
    {
        progress?.Report(new PatchProgress(completed, total, current, phase));
    }
}