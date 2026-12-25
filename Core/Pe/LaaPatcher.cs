using System.IO;

namespace DXVKManager.Core.Pe;

/// <summary>Outcome of applying or reverting the patch on a single file.</summary>
public sealed record PatchOutcome
{
    public required string Path { get; init; }

    public required bool Changed { get; init; }

    public required string Message { get; init; }

    public string? BackupPath { get; init; }
}

/// <summary>
/// Applies and reverts the LargeAddressAware flag on disk, keeping a backup of the
/// original image next to each patched file so Steam's verify can be undone locally.
/// </summary>
public static class LaaPatcher
{
    public const string BackupSuffix = ".laabak";

    public static PeTargetStatus Inspect(string path)
    {
        if (!File.Exists(path))
        {
            return new PeTargetStatus
            {
                Path = path,
                Exists = false,
                Is32Bit = false,
                IsLargeAddressAware = false,
                DllCharacteristics = 0,
                DllCharacteristicsOffset = 0,
                FileSize = 0,
            };
        }

        try
        {
            byte[] data = File.ReadAllBytes(path);
            PeImage image = PeImage.Parse(data);
            return new PeTargetStatus
            {
                Path = path,
                Exists = true,
                Is32Bit = image.Is32Bit,
                IsLargeAddressAware = image.IsLargeAddressAware,
                DllCharacteristics = image.DllCharacteristics,
                DllCharacteristicsOffset = image.DllCharacteristicsOffset,
                FileSize = data.Length,
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new PeTargetStatus
            {
                Path = path,
                Exists = true,
                Is32Bit = false,
                IsLargeAddressAware = false,
                DllCharacteristics = 0,
                DllCharacteristicsOffset = 0,
                FileSize = new FileInfo(path).Length,
                Error = ex.Message,
            };
        }
    }

    /// <summary>Sets the LAA bit. Writes a backup the first time a file is patched.</summary>
    public static PatchOutcome Apply(string path, bool keepBackup = true)
    {
        PeTargetStatus status = Inspect(path);
        if (!status.Exists)
        {
            return new PatchOutcome { Path = path, Changed = false, Message = "File not found." };
        }

        if (status.Error is not null)
        {
            return new PatchOutcome { Path = path, Changed = false, Message = $"Cannot read the image: {status.Error}" };
        }

        if (!status.Is32Bit)
        {
            return new PatchOutcome { Path = path, Changed = false, Message = "The image is not 32-bit; LAA does not apply." };
        }

        if (status.IsLargeAddressAware)
        {
            return new PatchOutcome { Path = path, Changed = false, Message = "Already patched." };
        }

        PeImage image = PeImage.Parse(File.ReadAllBytes(path));
        if (!image.TrySetLargeAddressAware(out byte[] patched))
        {
            return new PatchOutcome { Path = path, Changed = false, Message = "Already patched." };
        }

        string? backupPath = null;
        if (keepBackup)
        {
            backupPath = path + BackupSuffix;
            if (!File.Exists(backupPath))
            {
                File.Copy(path, backupPath);
            }
        }

        File.WriteAllBytes(path, patched);

        PeTargetStatus after = Inspect(path);
        if (!after.IsLargeAddressAware)
        {
            return new PatchOutcome
            {
                Path = path,
                Changed = false,
                BackupPath = backupPath,
                Message = "The write did not stick; the flag is still clear.",
            };
        }

        return new PatchOutcome
        {
            Path = path,
            Changed = true,
            BackupPath = backupPath,
            Message = $"Patch applied at offset 0x{status.DllCharacteristicsOffset:X}: "
                + $"0x{status.DllCharacteristics:X4} -> 0x{after.DllCharacteristics:X4}.",
        };
    }

    /// <summary>Restores the backup taken by <see cref="Apply"/>.</summary>
    public static PatchOutcome Restore(string path)
    {
        string backupPath = path + BackupSuffix;
        if (!File.Exists(backupPath))
        {
            return new PatchOutcome { Path = path, Changed = false, Message = "No backup found." };
        }

        File.Copy(backupPath, path, overwrite: true);

        PeTargetStatus after = Inspect(path);
        return new PatchOutcome
        {
            Path = path,
            Changed = !after.IsLargeAddressAware,
            BackupPath = backupPath,
            Message = after.IsLargeAddressAware
                ? "Restore did not clear the flag."
                : "Original image restored from backup.",
        };
    }
}