using System.IO;

namespace LaaPatcher.Core.Game;

/// <summary>
/// Mirrors the game directory into a staging folder using NTFS hard links, so the staged
/// tree costs directory entries rather than a second copy of several gigabytes of data.
/// Files that need to differ from the originals are replaced with real files by the caller.
/// </summary>
public static class GameTreeMirror
{
    /// <summary>
    /// Recreates <paramref name="destination"/> as a hard-link mirror of <paramref name="source"/>,
    /// skipping the staging folder itself and any patcher artefacts.
    /// </summary>
    public static void Build(string source, string destination, IEnumerable<string> skipRootEntries)
    {
        HashSet<string> skipped = new(skipRootEntries, StringComparer.OrdinalIgnoreCase);

        if (Directory.Exists(destination))
        {
            Directory.Delete(destination, recursive: true);
        }

        Directory.CreateDirectory(destination);
        MirrorDirectory(source, destination, skipped);
    }

    private static void MirrorDirectory(string source, string destination, HashSet<string> skipped)
    {
        foreach (string directory in Directory.EnumerateDirectories(source))
        {
            string name = Path.GetFileName(directory);
            if (skipped.Contains(name))
            {
                continue;
            }

            string target = Path.Combine(destination, name);
            Directory.CreateDirectory(target);
            MirrorDirectory(directory, target, skipped);
        }

        foreach (string file in Directory.EnumerateFiles(source))
        {
            string name = Path.GetFileName(file);
            if (skipped.Contains(name))
            {
                continue;
            }

            File.CreateHardLink(Path.Combine(destination, name), file);
        }
    }
}