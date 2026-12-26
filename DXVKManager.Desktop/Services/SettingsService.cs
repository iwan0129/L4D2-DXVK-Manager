using System.IO;
using System.Text.Json;
using DXVKManager.Core.Game;

namespace DXVKManager.Desktop.Services;

public sealed record PatcherSettings
{
    public string? GameDirectoryOverride { get; init; }

    public bool KeepBackups { get; init; } = true;

    public string LaunchScriptName { get; init; } = "l4d2_laa.bat";

    /// <summary>
    /// When off (the default) the patch is written into a hard-linked staging tree inside the game
    /// folder and the originals are never modified.
    /// </summary>
    public bool ReplaceOriginals { get; init; }

    public string LaunchArguments { get; init; } = "-noms -steam";

    /// <summary>
    /// The DXVK variant the installer selects, as a <see cref="DXVKVariant.Id"/>. Absent or unknown
    /// values mean upstream, which is what the installer did before variants existed.
    /// </summary>
    public string DxvkVariant { get; init; } = DXVKVariant.Upstream.Id;

    /// <summary>
    /// Last window geometry in DIPs, or null when never saved. The window falls back to its
    /// designed size and centered position when these are absent.
    /// </summary>
    public WindowBounds? Bounds { get; init; }
}

/// <summary>Persisted window geometry. Left/Top/Width/Height are in DIPs.</summary>
public sealed record WindowBounds
{
    public double Left { get; init; }

    public double Top { get; init; }

    public double Width { get; init; }

    public double Height { get; init; }

    public bool Maximized { get; init; }
}

/// <summary>Persists the user's choices next to the app's other data.</summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>
    /// The per-user folder holding the settings, the startup log and the WebView2 cache. The name
    /// predates the product rename to L4D2 DXVK Manager and is kept so existing settings, logs and
    /// cache survive the upgrade instead of being orphaned under a new folder.
    /// </summary>
    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "L4D2 LAA Patcher");

    private readonly string path = Path.Combine(DataDirectory, "settings.json");

    private PatcherSettings current = new();

    public PatcherSettings Current
    {
        get => current;
        private set
        {
            current = value;
            Save();
        }
    }

    public void Load()
    {
        try
        {
            if (File.Exists(path))
            {
                current = JsonSerializer.Deserialize<PatcherSettings>(File.ReadAllText(path)) ?? new PatcherSettings();
            }
        }
        catch (IOException)
        {
            current = new PatcherSettings();
        }
        catch (JsonException)
        {
            current = new PatcherSettings();
        }
    }

    public void SetGameDirectory(string? directory) => Current = Current with { GameDirectoryOverride = directory };

    public void SetKeepBackups(bool keep) => Current = Current with { KeepBackups = keep };

    public void SetLaunchScriptName(string name) => Current = Current with { LaunchScriptName = name };

    public void SetReplaceOriginals(bool replace) => Current = Current with { ReplaceOriginals = replace };

    public void SetLaunchArguments(string arguments) => Current = Current with { LaunchArguments = arguments };

    /// <summary>Remembers the DXVK variant the user picked, so the next install offers the same one.</summary>
    public void SetDxvkVariant(string variantId) => Current = Current with { DxvkVariant = variantId };

    public void SetWindowBounds(WindowBounds? bounds) => Current = Current with { Bounds = bounds };

    private void Save()
    {
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(path, JsonSerializer.Serialize(Current, Options));
    }
}