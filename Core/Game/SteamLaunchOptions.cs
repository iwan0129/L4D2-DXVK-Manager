using System.IO;

namespace DXVKManager.Core.Game;

/// <summary>
/// Reads the per-game launch options the user configured in Steam from its
/// userdata localconfig.vdf files.
/// </summary>
public static class SteamLaunchOptions
{
    /// <summary>Returns the LaunchOptions value Steam stores for the given app id, or null when absent.</summary>
    public static string? Read(string steamInstallPath, int appId)
    {
        string userdata = Path.Combine(steamInstallPath, "userdata");
        if (!Directory.Exists(userdata))
        {
            return null;
        }

        foreach (string userDirectory in Directory.GetDirectories(userdata))
        {
            string vdf = Path.Combine(userDirectory, "config", "localconfig.vdf");
            if (!File.Exists(vdf))
            {
                continue;
            }

            string? value = TryReadFromVdf(vdf, appId);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static string? TryReadFromVdf(string path, int appId)
    {
        try
        {
            bool inAppNode = false;
            bool expectingBrace = false;
            int depth = 0;

            foreach (string line in File.ReadLines(path))
            {
                string trimmed = line.Trim();

                if (!inAppNode)
                {
                    if (trimmed == $"\"{appId}\"")
                    {
                        expectingBrace = true;
                    }
                    else if (expectingBrace && trimmed.StartsWith('{'))
                    {
                        inAppNode = true;
                        depth = 1;
                        expectingBrace = false;
                    }
                    else if (!string.IsNullOrWhiteSpace(trimmed))
                    {
                        expectingBrace = false;
                    }

                    continue;
                }

                depth += trimmed.Count(c => c == '{');
                depth -= trimmed.Count(c => c == '}');

                if (trimmed.StartsWith("\"LaunchOptions\"", StringComparison.Ordinal))
                {
                    string? value = LastQuotedToken(trimmed);
                    if (value is not null)
                    {
                        return value;
                    }
                }

                if (depth <= 0)
                {
                    break;
                }
            }
        }
        catch (IOException)
        {
            return null;
        }

        return null;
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