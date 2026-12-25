using System.IO;
using DXVKManager.Core.Pe;

namespace DXVKManager.Core.Game;

/// <summary>
/// Resolves the Left 4 Dead 2 install directory and the binaries that need the LAA flag.
/// left4dead2.exe is the process image and therefore the one that decides the 2 GB limit;
/// engine.dll is patched as well because the game loads it into the same process.
/// </summary>
public static class L4D2Targets
{
    public const int AppId = 550;

    public const string GameFolderName = "Left 4 Dead 2";

    public static string? FindGameDirectory(string? installPath = null)
    {
        string? steam = installPath ?? SteamLocator.InstallPathFromRegistry();
        if (string.IsNullOrEmpty(steam) || !Directory.Exists(steam))
        {
            return null;
        }

        foreach (string library in SteamLocator.GetLibraryFolders(steam!))
        {
            string candidate = Path.Combine(library, "steamapps", "common", GameFolderName);
            if (File.Exists(Path.Combine(candidate, "left4dead2.exe")))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>The binaries to patch, in the order they should be reported.</summary>
    public static IReadOnlyList<string> GetTargetPaths(string gameDirectory) =>
    [
        Path.Combine(gameDirectory, "left4dead2.exe"),
        Path.Combine(gameDirectory, "bin", "engine.dll"),
    ];

    public static IReadOnlyList<PeTargetStatus> Inspect(string gameDirectory) =>
        GetTargetPaths(gameDirectory).Select(Core.Pe.LaaPatcher.Inspect).ToArray();
}