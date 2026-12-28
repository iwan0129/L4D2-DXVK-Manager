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

    public PatchService(SettingsService settings)
        : this(settings, new DXVKInstaller(releases: new DXVKReleaseResolver(log: LogDXVK), log: LogDXVK))
    {
    }

    public PatchService(SettingsService settings, DXVKInstaller dxvk)
    {
        this.settings = settings;
        this.dxvk = dxvk;
    }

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
    public async Task<PatchOutcome> ApplyAsync(
        string gameDirectory,
        string path,
        IProgress<PatchProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!settings.Current.ReplaceOriginals)
        {
            return await ApplyStagedAsync(gameDirectory, path, cancellationToken).ConfigureAwait(false);
        }

        Report(progress, 0, 1, path, "Patching binary");
        PatchOutcome outcome = await Task.Run(() => Core.Pe.LaaPatcher.Apply(path, settings.Current.KeepBackups), cancellationToken)
            .ConfigureAwait(false);
        if (outcome.Changed)
        {
            // Keep the patched image next to the binary so the launch script can restore it
            // without needing this app to be installed anywhere.
            await Task.Run(() => File.Copy(path, PatchedSuffix(path), overwrite: true), cancellationToken).ConfigureAwait(false);
        }

        Report(progress, 1, 1, path, "Patching binary");
        return outcome;
    }

    private async Task<PatchOutcome> ApplyStagedAsync(string gameDirectory, string path, CancellationToken cancellationToken)
    {
        string staged = StagedPath(gameDirectory, path);
        if (!await Task.Run(() => File.Exists(staged), cancellationToken).ConfigureAwait(false))
        {
            return new PatchOutcome { Path = path, Changed = false, Message = "Staged copy is missing - build the patched tree first." };
        }

        return await Task.Run(() => Core.Pe.LaaPatcher.Apply(staged, settings.Current.KeepBackups), cancellationToken).ConfigureAwait(false);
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
    public static async Task<StagingResult> BuildStagingAsync(
        string gameDirectory,
        IProgress<PatchProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> targets = L4D2Targets.GetTargetPaths(gameDirectory);
        await GameTreeMirror.BuildAsync(gameDirectory, StagingDirectory(gameDirectory), [StagingFolderName], progress, cancellationToken)
            .ConfigureAwait(false);

        int patched = 0;
        List<string> problems = [];
        int index = 0;
        foreach (string target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string staged = StagedPath(gameDirectory, target);
            Report(progress, index + 1, targets.Count, target, "Patching staged binaries");
            if (!await Task.Run(() => File.Exists(target), cancellationToken).ConfigureAwait(false))
            {
                problems.Add($"{Path.GetFileName(target)}: source binary is missing.");
                index++;
                continue;
            }

            // The staged file is a hard link to the original, so unlink it before writing.
            await Task.Run(() => { File.Delete(staged); File.Copy(target, staged); }, cancellationToken).ConfigureAwait(false);

            // The staged tree is rebuilt on demand, so no per-file backups are kept inside it.
            PatchOutcome outcome = await Task.Run(() => Core.Pe.LaaPatcher.Apply(staged, keepBackup: false), cancellationToken)
                .ConfigureAwait(false);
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
    /// <see cref="LaunchPatchedAsync"/> builds the staged tree on demand and a current tree gates it.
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
    /// Starts the patched executable. With <paramref name="replaceOriginals"/> off that is the
    /// staged copy, so the staged tree is built first when it is missing or stale; with the
    /// originals replaced the game file is already patched and no staged tree is needed.
    /// </summary>
    public async Task<LaunchResult> LaunchPatchedAsync(
        string gameDirectory,
        string? arguments = null,
        bool replaceOriginals = false,
        CancellationToken cancellationToken = default)
    {
        if (!replaceOriginals && !await Task.Run(() => StagingIsCurrent(gameDirectory), cancellationToken).ConfigureAwait(false))
        {
            await BuildStagingAsync(gameDirectory, cancellationToken: cancellationToken).ConfigureAwait(false);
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
            Process.Start(start);
            return new LaunchResult(true, $"Started {Path.GetFileName(exe)} {args}".Trim());
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or Win32Exception)
        {
            return new LaunchResult(false, exception.Message);
        }
    }

    /// <summary>
    /// Whether <see cref="RestoreAsync"/> has anything to undo for <paramref name="path"/> in the given
    /// mode: the staged copy in folder mode, otherwise the backup and patched copy taken in place.
    /// </summary>
    public static bool CanRevert(string gameDirectory, string path, bool replaceOriginals) =>
        replaceOriginals
            ? File.Exists(path + Core.Pe.LaaPatcher.BackupSuffix) || File.Exists(PatchedSuffix(path))
            : File.Exists(StagedPath(gameDirectory, path));

    public async Task<PatchOutcome> RestoreAsync(
        string gameDirectory,
        string path,
        CancellationToken cancellationToken = default)
    {
        if (!settings.Current.ReplaceOriginals)
        {
            string staged = StagedPath(gameDirectory, path);
            if (await Task.Run(() => File.Exists(staged), cancellationToken).ConfigureAwait(false))
            {
                await Task.Run(() => File.Delete(staged), cancellationToken).ConfigureAwait(false);
                return new PatchOutcome { Path = path, Changed = true, Message = "Removed the staged copy; the original binary was never modified." };
            }

            return new PatchOutcome { Path = path, Changed = false, Message = "No staged copy to remove." };
        }

        PatchOutcome outcome = await Task.Run(() => Core.Pe.LaaPatcher.Restore(path), cancellationToken).ConfigureAwait(false);
        if (await Task.Run(() => File.Exists(PatchedSuffix(path)), cancellationToken).ConfigureAwait(false))
        {
            await Task.Run(() => File.Delete(PatchedSuffix(path)), cancellationToken).ConfigureAwait(false);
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

    public async Task<string> WriteLaunchScriptAsync(
        string gameDirectory,
        CancellationToken cancellationToken = default)
    {
        string path = Path.Combine(gameDirectory, settings.Current.LaunchScriptName);
        await File.WriteAllTextAsync(path, BuildLaunchScript(gameDirectory), new UTF8Encoding(false), cancellationToken)
            .ConfigureAwait(false);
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
    public Task<DXVKUpdateState> CheckDXVKUpdateAsync(
        string gameDirectory,
        DXVKVariant? variant = null,
        CancellationToken cancellationToken = default) =>
        dxvk.CheckUpdateAsync(DXVKDirectory(gameDirectory, settings.Current.ReplaceOriginals), variant, cancellationToken);

    public Task<DXVKResult> InstallDXVKAsync(
        string gameDirectory,
        DXVKVariant? variant = null,
        IProgress<PatchProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        dxvk.InstallAsync(DXVKDirectory(gameDirectory, settings.Current.ReplaceOriginals), variant, progress, cancellationToken);

    public DXVKResult RemoveDXVK(string gameDirectory) =>
        DXVKInstaller.Remove(DXVKDirectory(gameDirectory, settings.Current.ReplaceOriginals), LogDXVK);
}

/// <summary>Outcome of building the hard-linked, patched staging tree.</summary>
public sealed record StagingResult(string Directory, int Patched, IReadOnlyList<string> Problems);

/// <summary>Outcome of starting the patched executable.</summary>
public sealed record LaunchResult(bool Started, string Message);