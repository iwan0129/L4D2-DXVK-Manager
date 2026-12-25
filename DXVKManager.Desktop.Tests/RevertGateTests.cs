using System.IO;
using System.Linq;
using DXVKManager.Core.Pe;
using DXVKManager.Desktop.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DXVKManager.Desktop.Tests;

/// <summary>
/// Revert is only offered when the current mode actually has something to undo.
/// </summary>
[TestClass]
public class RevertGateTests
{
    private const int PeHeader = 0x80;
    private const int OptionalHeader = PeHeader + 24;

    private string gameDirectory = null!;
    private string exe = null!;

    [TestInitialize]
    public void SetUp()
    {
        gameDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(Path.Combine(gameDirectory, "bin"));
        exe = Path.Combine(gameDirectory, "left4dead2.exe");
        File.WriteAllBytes(exe, BuildImage(0x0002));
    }

    [TestCleanup]
    public void TearDown() => Directory.Delete(gameDirectory, recursive: true);

    /// <summary>Builds a minimal image whose only relevant field is DllCharacteristics.</summary>
    private static byte[] BuildImage(ushort dllCharacteristics)
    {
        byte[] data = new byte[512];
        data[0] = (byte)'M';
        data[1] = (byte)'Z';
        BitConverter.TryWriteBytes(data.AsSpan(0x3C, 4), PeHeader);
        BitConverter.TryWriteBytes(data.AsSpan(PeHeader, 4), 0x00004550);
        BitConverter.TryWriteBytes(data.AsSpan(PeHeader + 4, 2), PeImage.MachineI386);
        BitConverter.TryWriteBytes(data.AsSpan(OptionalHeader, 2), (ushort)0x010B);
        BitConverter.TryWriteBytes(data.AsSpan(OptionalHeader + 70, 2), dllCharacteristics);
        return data;
    }

    [TestMethod]
    public void NothingToRevertBeforePatching()
    {
        Assert.IsFalse(PatchService.CanRevert(gameDirectory, exe, replaceOriginals: false));
        Assert.IsFalse(PatchService.CanRevert(gameDirectory, exe, replaceOriginals: true));
    }

    [TestMethod]
    public void StagedModeRevertsTheStagedCopy()
    {
        string staged = PatchService.StagedPath(gameDirectory, exe);
        Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
        File.WriteAllBytes(staged, BuildImage(0x8000));

        Assert.IsTrue(PatchService.CanRevert(gameDirectory, exe, replaceOriginals: false));
        // The in-place file was never touched, so there is nothing to undo in place.
        Assert.IsFalse(PatchService.CanRevert(gameDirectory, exe, replaceOriginals: true));
    }

    [TestMethod]
    public void ReplaceModeRevertsTheBackup()
    {
        LaaPatcher.Apply(exe, keepBackup: true);

        Assert.IsTrue(PatchService.CanRevert(gameDirectory, exe, replaceOriginals: true));
        // No staged tree was built, so folder mode has nothing to remove.
        Assert.IsFalse(PatchService.CanRevert(gameDirectory, exe, replaceOriginals: false));
    }

    [TestMethod]
    public void ReplaceModeRevertsThePatchedCopyAlone()
    {
        // The launch script leaves a .laapatched copy behind even when no backup exists.
        File.WriteAllBytes(PatchService.PatchedSuffix(exe), BuildImage(0x8000));

        Assert.IsTrue(PatchService.CanRevert(gameDirectory, exe, replaceOriginals: true));
    }

    [TestMethod]
    public void BulkRevertOnlyPicksRevertableTargets()
    {
        string dll = Path.Combine(gameDirectory, "bin", "engine.dll");
        File.WriteAllBytes(dll, BuildImage(0x0002));
        LaaPatcher.Apply(exe, keepBackup: true);

        string[] paths = { exe, dll };
        string[] revertable = paths
            .Where(p => PatchService.CanRevert(gameDirectory, p, replaceOriginals: true))
            .ToArray();

        Assert.AreSequenceEqual(new[] { exe }, revertable);
    }
}