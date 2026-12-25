using System.IO;

namespace DxvkManager.Core.Diagnostics;

/// <summary>
/// Appends timestamped lines to a log file, trimming it when it grows past the limit so
/// a long-lived patcher does not accumulate an unbounded log.
/// </summary>
public static class BoundedFileLogger
{
    private const long MaxBytes = 10 * 1024 * 1024;

    public static void Append(string path, string message)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}";

        if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
        {
            string[] tail = File.ReadLines(path).Skip(2000).ToArray();
            File.WriteAllLines(path, tail);
        }

        File.AppendAllText(path, line);
    }
}