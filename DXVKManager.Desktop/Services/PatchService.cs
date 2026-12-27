using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using DXVKManager.Core.Diagnostics;
using DXVKManager.Core.Game;
using DXVKManager.Core.Pe;

namespace DXVKManager.Desktop.Services;

/// <summary>
/// Ties the PE patcher to the resolved game directory and owns the launch-script
/// workaround that keeps Steam's "verify integrity" from undoing the patch.
/// </summary>
public sealed class PatchService
{
    public const string StagingFolderName = ".laapatched";

    private readonly SettingsService settings;
    private readonly DXVKInstaller dxvk;
    private readonly Action<string, string?> setUserEnvironment;

    public PatchService(SettingsService settings)
        : this(settings, new DXVKInstaller(releases: new DXVKReleaseResolver(log: LogDXVK), log: LogDXVK))
    {
    }

    public PatchService(SettingsService settings, DXVKInstaller dxvk)
        : this(settings, dxvk, SetUserEnvironmentVariable)
    {
    }

    public PatchService(SettingsService settings, DXVKInstaller dxvk, Action<string, string?> setUserEnvironment)
    {
        this.settings = settings;
        this.dxvk = dxvk;
        this.setUserEnvironment = setUserEnvironment;
    }

    /// <summary>
    /// Writes an environment variable that outlives this process, so a game Steam launches itself
    /// still sees it. User scope keeps the change to the current account and needs no elevation.
    /// </summary>
    private static void SetUserEnvironmentVariable(string name, string? value) =>
        Environment.SetEnvironmentVariable(name, value, EnvironmentVariableTarget.User);

    /// <summary>
    /// Keeps the user-level <see cref="DXVKVariant.ForceWindowedEnvironmentVariable"/> in sync with
    /// the variant that is on disk. The process-level override in <see cref="LaunchPatched"/> only
    /// covers launches from this app; Steam starts the game itself, so the variable has to live in
    /// the user environment for those launches too. A <c>null</c> value removes it.
    /// </summary>
    private void SyncForcedWindowed(DXVKVariant variant)
    {
        string name = DXVKVariant.ForceWindowedEnvironmentVariable;
        bool force = variant.ForcesWindowed;
        setUserEnvironment(name, force ? "1" : null);
        LogDXVK(force
            ? $"dxvk env: {name}=1 written to the user environment for {variant.Id}"
            : $"dxvk env: {name} removed from the user environment ({variant.Id})");
    }

    /// <summary>
    /// The short note appended to an install or remove message when the user-level override changed,
    /// so the UI states what now applies to games Steam launches.
    /// </summary>
    private static string ForcedWindowedNote(DXVKVariant variant) =>
        variant.ForcesWindowed
            ? $" {DXVKVariant.ForceWindowedEnvironmentVariable}=1 is set in the user environment; restart Steam so it passes the variable to the game."
            : $" {DXVKVariant.ForceWindowedEnvironmentVariable} was removed from the user environment.";

    /// <summary>The bounded startup log every DXVK step is recorded to.</summary>
    private static string DXVKLogPath => Path.Combine(SettingsService.DataDirectory, "startup.log");

    private static void LogDXVK(string message) => BoundedFileLogger.Append(DXVKLogPath, message);

    public string? ResolveGameDirectory()
    {
        string? override_ = settings.Current.GameDirectoryOverride;
        if (!string.IsNullOrEmpty(override_) && Directory.Exists(override_))
        {
            return override_;
        }

        return L4D2Targets.FindGameDirectory();
    }

    public bool ReplaceOriginals => settings.Current.ReplaceOriginals;

    public string LaunchArguments => settings.Current.LaunchArguments;

    public void SetLaunchArguments(string arguments) => settings.SetLaunchArguments(arguments);

    public void SetReplaceOriginals(bool replace) => settings.SetReplaceOriginals(replace);

    /// <summary>Returns the launch options Steam has stored for Left 4 Dead 2, or null when none are set.</summary>
    public static string? SteamLaunchArguments()
    {
        string? installPath = SteamLocator.InstallPathFromRegistry();
        return installPath is null ? null : SteamLaunchOptions.Read(installPath, L4D2Targets.AppId);
    }

    /// <summary>
    /// Reports the state of the binaries the game would actually run, following the current patch
    /// mode.
    /// </summary>
    public IReadOnlyList<PeTargetStatus> Inspect(string gameDirectory) =>
        InspectStatuses(gameDirectory, settings.Current.ReplaceOriginals);

    /// <summary>
    /// Reports the state of the binaries the game would actually run in the given patch mode: the
    /// staged copies when the originals are kept intact, otherwise the files in place. Switching
    /// modes therefore re-evaluates the status instead of keeping the previous mode's reading.
    /// </summary>
    public static IReadOnlyList<PeTargetStatus> InspectStatuses(string gameDirectory, bool replaceOriginals)
    {
        if (replaceOriginals)
        {
            return L4D2Targets.Inspect(gameDirectory);
        }

        return L4D2Targets.GetTargetPaths(gameDirectory)
            .Select(path => File.Exists(StagedPath(gameDirectory, path))
                ? Core.Pe.LaaPatcher.Inspect(StagedPath(gameDirectory, path))
                : Core.Pe.LaaPatcher.Inspect(path))
            .ToArray();
    }

    /// <summary>
    /// Patches a single binary. With <see cref="PatcherSettings.ReplaceOriginals"/> off the game
    /// files are left untouched and only the staged copies are written; with it on the binary in
    /// place is patched and a <c>.laapatched</c> copy is kept for the launch script.
    /// </summary>
    public PatchOutcome Apply(string gameDirectory, string path, IProgress<PatchProgress>? progress = null)
    {
        if (!settings.Current.ReplaceOriginals)
        {
            return ApplyStaged(gameDirectory, path);
        }

        Report(progress, 0, 1, path, "Patching binary");
        PatchOutcome outcome = Core.Pe.LaaPatcher.Apply(path, settings.Current.KeepBackups);
        if (outcome.Changed)
        {
            // Keep the patched image next to the binary so the launch script can restore it
            // without needing this app to be installed anywhere.
            File.Copy(path, PatchedSuffix(path), overwrite: true);
        }

        Report(progress, 1, 1, path, "Patching binary");
        return outcome;
    }

    private PatchOutcome ApplyStaged(string gameDirectory, string path)
    {
        string staged = StagedPath(gameDirectory, path);
        if (!File.Exists(staged))
        {
            return new PatchOutcome { Path = path, Changed = false, Message = "Staged copy is missing - build the patched tree first." };
        }

        return Core.Pe.LaaPatcher.Apply(staged, settings.Current.KeepBackups);
    }

    public static string StagingDirectory(string gameDirectory) => Path.Combine(gameDirectory, StagingFolderName);

    public static string StagedPath(string gameDirectory, string targetPath)
    {
        string relative = Path.GetRelativePath(gameDirectory, targetPath);
        return Path.Combine(StagingDirectory(gameDirectory), relative);
    }

    /// <summary>
    /// Rebuilds the hard-linked staging tree and writes the patched images into it, leaving every
    /// original game file untouched.
    /// </summary>
    public StagingResult BuildStaging(string gameDirectory, IProgress<PatchProgress>? progress = null)
    {
        IReadOnlyList<string> targets = L4D2Targets.GetTargetPaths(gameDirectory);
        GameTreeMirror.Build(gameDirectory, StagingDirectory(gameDirectory), [StagingFolderName], progress);

        int patched = 0;
        List<string> problems = [];
        int index = 0;
        foreach (string target in targets)
        {
            string staged = StagedPath(gameDirectory, target);
            Report(progress, index + 1, targets.Count, target, "Patching staged binaries");
            if (!File.Exists(target))
            {
                problems.Add($"{Path.GetFileName(target)}: source binary is missing.");
                index++;
                continue;
            }

            // The staged file is a hard link to the original, so unlink it before writing.
            File.Delete(staged);
            File.Copy(target, staged);

            // The staged tree is rebuilt on demand, so no per-file backups are kept inside it.
            PatchOutcome outcome = Core.Pe.LaaPatcher.Apply(staged, keepBackup: false);
            if (outcome.Changed)
            {
                patched++;
            }
            else if (outcome.Message is not "Already patched.")
            {
                problems.Add($"{Path.GetFileName(staged)}: {outcome.Message}");
            }

            index++;
        }

        Report(progress, targets.Count, targets.Count, string.Empty, "Patching staged binaries");
        return new StagingResult(StagingDirectory(gameDirectory), patched, problems);
    }

    private static void Report(IProgress<PatchProgress>? progress, int completed, int total, string current, string phase)
    {
        progress?.Report(new PatchProgress(completed, total, current, phase));
    }

    public static bool StagingIsCurrent(string gameDirectory)
    {
        string staging = StagingDirectory(gameDirectory);
        if (!Directory.Exists(staging))
        {
            return false;
        }

        foreach (string target in L4D2Targets.GetTargetPaths(gameDirectory))
        {
            string staged = StagedPath(gameDirectory, target);
            if (!File.Exists(staged) || !Core.Pe.LaaPatcher.Inspect(staged).IsLargeAddressAware)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether "Launch patched" may run. With <c>ReplaceOriginals</c> on the game file is patched
    /// in place and no staged tree is needed, so a resolved game directory is enough; otherwise
    /// <see cref="LaunchPatched"/> builds the staged tree on demand and a current tree gates it.
    /// </summary>
    public static bool CanLaunch(string? gameDirectory, bool replaceOriginals, bool staged) =>
        gameDirectory is not null && (replaceOriginals || staged);

    /// <summary>
    /// Whether launching from <paramref name="gameDirectory"/> is safe without building anything
    /// first: always true with the originals replaced, otherwise only with a current staged tree.
    /// </summary>
    public static bool LaunchNeedsBuild(string? gameDirectory, bool replaceOriginals) =>
        gameDirectory is not null && !replaceOriginals && !StagingIsCurrent(gameDirectory);

    /// <summary>
    /// Which executable to start and from where: with the originals replaced the patched image is
    /// the game file itself, otherwise the hard-linked copy in the staged tree.
    /// </summary>
    public static (string Exe, string WorkingDirectory) LaunchTarget(string gameDirectory, bool replaceOriginals)
    {
        string target = L4D2Targets.GetTargetPaths(gameDirectory)[0];
        return replaceOriginals
            ? (target, gameDirectory)
            : (StagedPath(gameDirectory, target), StagingDirectory(gameDirectory));
    }

    /// <summary>
    /// Environment overrides for the launched game, keyed by variable name. Only the gplasync fork
    /// needs one: it forces the swap chain windowed so an alt-tab cannot drop the game into
    /// exclusive fullscreen. Upstream gets an empty set and launches exactly as before.
    /// </summary>
    public static IReadOnlyDictionary<string, string> LaunchEnvironment(string variantId) =>
        DXVKVariant.FromId(variantId).ForcesWindowed
            ? new Dictionary<string, string> { [DXVKVariant.ForceWindowedEnvironmentVariable] = "1" }
            : new Dictionary<string, string>();

    /// <summary>
    /// Starts the patched executable. With <paramref name="replaceOriginals"/> off that is the
    /// staged copy, so the staged tree is built first when it is missing or stale; with the
    /// originals replaced the game file is already patched and no staged tree is needed.
    /// </summary>
    public LaunchResult LaunchPatched(string gameDirectory, string? arguments = null, bool replaceOriginals = false)
    {
        if (!replaceOriginals && !StagingIsCurrent(gameDirectory))
        {
            BuildStaging(gameDirectory);
        }

        (string exe, string workingDirectory) = LaunchTarget(gameDirectory, replaceOriginals);
        if (!File.Exists(exe))
        {
            return new LaunchResult(false, replaceOriginals
                ? $"Patched executable is missing: {exe}"
                : $"Staged executable is missing: {exe}");
        }

        string args = string.IsNullOrWhiteSpace(arguments) ? settings.Current.LaunchArguments : arguments;
        if (string.IsNullOrWhiteSpace(args))
        {
            // Fall back to the launch options the user configured in Steam itself.
            args = SteamLaunchArguments() ?? string.Empty;
        }
        try
        {
            ProcessStartInfo start = new(exe)
            {
                WorkingDirectory = workingDirectory,
                Arguments = args,
                UseShellExecute = false,
            };
            foreach ((string name, string value) in LaunchEnvironment(settings.Current.DxvkVariant))
            {
                start.Environment[name] = value;
            }

            Process.Start(start);
            return new LaunchResult(true, $"Started {Path.GetFileName(exe)} {args}".Trim());
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or Win32Exception)
        {
            return new LaunchResult(false, exception.Message);
        }
    }

    /// <summary>
    /// Whether <see cref="Restore"/> has anything to undo for <paramref name="path"/> in the given
    /// mode: the staged copy in folder mode, otherwise the backup and patched copy taken in place.
    /// </summary>
    public static bool CanRevert(string gameDirectory, string path, bool replaceOriginals) =>
        replaceOriginals
            ? File.Exists(path + Core.Pe.LaaPatcher.BackupSuffix) || File.Exists(PatchedSuffix(path))
            : File.Exists(StagedPath(gameDirectory, path));

    public PatchOutcome Restore(string gameDirectory, string path)
    {
        if (!settings.Current.ReplaceOriginals)
        {
            string staged = StagedPath(gameDirectory, path);
            if (File.Exists(staged))
            {
                File.Delete(staged);
                return new PatchOutcome { Path = path, Changed = true, Message = "Removed the staged copy; the original binary was never modified." };
            }

            return new PatchOutcome { Path = path, Changed = false, Message = "No staged copy to remove." };
        }

        PatchOutcome outcome = Core.Pe.LaaPatcher.Restore(path);
        if (File.Exists(PatchedSuffix(path)))
        {
            File.Delete(PatchedSuffix(path));
        }

        return outcome;
    }

    public static string PatchedSuffix(string path) => path + ".laapatched";

    /// <summary>
    /// Steam's verify compares against the depot manifest, which lists the original
    /// binaries, so the patch has to be re-applied on every launch. The script does that
    /// by copying the patched images back over the game files.
    /// </summary>
    public static string BuildLaunchScript(string gameDirectory)
    {
        StringBuilder script = new();
        script.AppendLine("@echo off");
        script.AppendLine("rem Restores the LargeAddressAware images before each launch, so Steam's");
        script.AppendLine("rem \"verify integrity of game files\" cannot undo the patch.");
        script.AppendLine("set \"L4D2_DIR=" + gameDirectory + "\"");
        foreach (string target in L4D2Targets.GetTargetPaths(gameDirectory))
        {
            string patched = PatchedSuffix(target);
            script.AppendLine(CultureInfo.InvariantCulture, $"if exist \"{patched}\" copy /y \"{patched}\" \"{target}\" >nul");
        }

        script.AppendLine("%*");
        return script.ToString();
    }

    public string WriteLaunchScript(string gameDirectory)
    {
        string path = Path.Combine(gameDirectory, settings.Current.LaunchScriptName);
        File.WriteAllText(path, BuildLaunchScript(gameDirectory), new UTF8Encoding(false));
        return path;
    }

    public string BuildLaunchOption(string gameDirectory) =>
        $"\"{Path.Combine(gameDirectory, settings.Current.LaunchScriptName)}\" %command%";

    /// <summary>
    /// The folder DXVK belongs in: the staged tree once a patch has been installed, otherwise the
    /// game directory itself.
    /// </summary>
    public static string DXVKDirectory(string gameDirectory) => DXVKDirectory(gameDirectory, replaceOriginals: false);

    /// <summary>
    /// The folder DXVK belongs in for the current patch mode. With the originals replaced the game
    /// directory runs the patched image directly, so DXVK has to sit there even when a staged tree
    /// is left over from an earlier folder-variant run.
    /// </summary>
    public static string DXVKDirectory(string gameDirectory, bool replaceOriginals) =>
        !replaceOriginals && Directory.Exists(StagingDirectory(gameDirectory))
            ? StagingDirectory(gameDirectory)
            : gameDirectory;

    /// <summary>Reports whether the DXVK wrapper is present in the patch folder.</summary>
    public DXVKState InspectDXVK(string gameDirectory) => DXVKInstaller.Inspect(DXVKDirectory(gameDirectory, settings.Current.ReplaceOriginals));

    /// <summary>The DXVK variant the user last selected, persisted across runs.</summary>
    public string DxvkVariant => settings.Current.DxvkVariant;

    public void SetDxvkVariant(string variantId) => settings.SetDxvkVariant(DXVKVariant.FromId(variantId).Id);

    /// <summary>
    /// Compares the installed wrapper with the newest published release of <paramref name="variant"/>,
    /// so the UI can enable the install button only when a first install, a variant switch, or an
    /// upgrade is possible.
    /// </summary>
    public DXVKUpdateState CheckDXVKUpdate(string gameDirectory, DXVKVariant? variant = null) =>
        dxvk.CheckUpdate(DXVKDirectory(gameDirectory, settings.Current.ReplaceOriginals), variant);

    public DXVKResult InstallDXVK(string gameDirectory, DXVKVariant? variant = null, IProgress<PatchProgress>? progress = null)
    {
        DXVKVariant selected = variant ?? DXVKVariant.Upstream;
        DXVKResult result = dxvk.Install(DXVKDirectory(gameDirectory, settings.Current.ReplaceOriginals), selected, progress);
        if (!result.Success)
        {
            return result;
        }

        SyncForcedWindowed(selected);
        return result with { Message = result.Message + ForcedWindowedNote(selected) };
    }

    /// <summary>
    /// Re-applies the user-level override for an install that is already on disk. The install button
    /// stays disabled while the selected variant is current, so without this a folder holding
    /// gplasync would never get the variable until the user switched variants and back.
    /// </summary>
    public void SyncForcedWindowedAtStartup() => SyncForcedWindowedAtStartup(ResolveGameDirectory());

    public void SyncForcedWindowedAtStartup(string? gameDirectory)
    {
        if (gameDirectory is null)
        {
            return;
        }

        DXVKState state = DXVKInstaller.Inspect(DXVKDirectory(gameDirectory, settings.Current.ReplaceOriginals));
        if (!state.Installed)
        {
            return;
        }

        SyncForcedWindowed(DXVKVariant.FromId(state.InstalledVariant));
    }

    public DXVKResult RemoveDXVK(string gameDirectory)
    {
        DXVKResult result = DXVKInstaller.Remove(DXVKDirectory(gameDirectory, settings.Current.ReplaceOriginals), LogDXVK);

        // The wrapper is gone, so the override the fork needed no longer applies to any game.
        SyncForcedWindowed(DXVKVariant.Upstream);
        return result.Success
            ? result with { Message = result.Message + ForcedWindowedNote(DXVKVariant.Upstream) }
            : result;
    }
}

/// <summary>Outcome of building the hard-linked, patched staging tree.</summary>
public sealed record StagingResult(string Directory, int Patched, IReadOnlyList<string> Problems);

/// <summary>Outcome of starting the patched executable.</summary>
public sealed record LaunchResult(bool Started, string Message);