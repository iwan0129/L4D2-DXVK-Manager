using System.IO;
using System.IO.Compression;

namespace DXVKManager.Core.Archive;

/// <summary>
/// Minimal reader for the zip archive the gplasync fork publishes. Only the member the installer
/// needs is ever written to disk; everything else is ignored.
/// </summary>
public static class ZipArchive
{
    /// <summary>
    /// Matches a member against the requested path, allowing any folder prefix the archive puts in
    /// front of every entry.
    /// </summary>
    private static bool Matches(string name, string wanted) =>
        name == wanted || name.EndsWith("/" + wanted, StringComparison.Ordinal);

    /// <summary>
    /// Reads <paramref name="zipStream"/> and writes the member called
    /// <paramref name="memberName"/> into <paramref name="destinationDirectory"/>. Returns the written
    /// path, or null when the member is not present.
    /// </summary>
    public static string? ExtractMember(Stream zipStream, string memberName, string destinationDirectory)
    {
        string wanted = Normalize(memberName);
        using (System.IO.Compression.ZipArchive archive = new(zipStream, ZipArchiveMode.Read, leaveOpen: false))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (entry.Length == 0 || !Matches(Normalize(entry.FullName), wanted))
                {
                    continue;
                }

                Directory.CreateDirectory(destinationDirectory);
                string target = Path.Combine(destinationDirectory, Path.GetFileName(entry.FullName));
                using Stream source = entry.Open();
                using FileStream output = File.Create(target);
                source.CopyTo(output);
                return target;
            }
        }

        return null;
    }

    private static string Normalize(string path) =>
        path.Replace('\\', '/').Trim('/').ToLowerInvariant();
}