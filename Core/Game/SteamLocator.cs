using System.IO;
using Microsoft.Win32;

namespace DxvkManager.Core.Game;

/// <summary>
/// Locates the Steam installation and its library folders so the game directory can be
/// found without asking the user to type a path.
/// </summary>
public static class SteamLocator
{
    private const string Wow6432Key = @"SOFTWARE\WOW6432Node\Valve\Steam";
    private const string CurrentUserKey = @"SOFTWARE\Valve\Steam";

    public static string? InstallPathFromRegistry()
    {
        string?[] keys =
        [
            TryRead(RegistryHive.LocalMachine, Wow6432Key),
            TryRead(RegistryHive.LocalMachine, CurrentUserKey),
            TryRead(RegistryHive.CurrentUser, CurrentUserKey),
        ];

        return keys.FirstOrDefault(path => !string.IsNullOrEmpty(path) && Directory.Exists(path));
    }

    private static string? TryRead(RegistryHive hive, string key)
    {
        try
        {
            using RegistryKey? root = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using RegistryKey? sub = root?.OpenSubKey(key);
            return sub?.GetValue("InstallPath") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Reads the library folder list from libraryfolders.vdf, falling back to the install path.</summary>
    public static IReadOnlyList<string> GetLibraryFolders(string installPath)
    {
        List<string> folders = [installPath];
        string vdf = Path.Combine(installPath, "config", "libraryfolders.vdf");
        if (!File.Exists(vdf))
        {
            return folders;
        }

        foreach (string line in File.ReadLines(vdf))
        {
            // Lines look like:  "1"  "D:\\SteamLibrary"  — the path is the last quoted token.
            string? value = LastQuotedToken(line);
            if (value is not null && Directory.Exists(value) && !folders.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                folders.Add(value);
            }
        }

        return folders;
    }

    private static string? LastQuotedToken(string line)
    {
        int end = line.LastIndexOf('"');
        if (end < 0)
        {
            return null;
        }

        int start = line.LastIndexOf('"', end - 1);
        if (start < 0 || end == start)
        {
            return null;
        }

        return line[(start + 1)..end].Replace("\\\\", "\\");
    }
}