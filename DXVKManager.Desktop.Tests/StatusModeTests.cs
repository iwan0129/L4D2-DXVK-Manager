using System.IO;
using DXVKManager.Desktop.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DXVKManager.Desktop.Tests;

/// <summary>
/// The status list has to follow the patch mode, so toggling "Replace the original binaries"
/// re-evaluates it instead of keeping the previous mode's reading.
/// </summary>
[TestClass]
public class StatusModeTests
{
    private const int PeHeader = 0x80;
    private const int OptionalHeader = PeHeader + 24;

    private string gameDirectory = null!;

    [TestInitialize]
    public void SetUp()
    {
        gameDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(Path.Combine(gameDirectory, "bin"));
        File.WriteAllBytes(Path.Combine(gameDirectory, "left4dead2.exe"), BuildImage(0x0002));
        File.WriteAllBytes(Path.Combine(gameDirectory, "bin", "engine.dll"), BuildImage(0x0002));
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
        BitConverter.TryWriteBytes(data.AsSpan(PeHeader + 4, 2), DXVKManager.Core.Pe.PeImage.MachineI386);
        BitConverter.TryWriteBytes(data.AsSpan(OptionalHeader, 2), (ushort)0x010B);
        BitConverter.TryWriteBytes(data.AsSpan(OptionalHeader + 70, 2), dllCharacteristics);
        return data;
    }

    /// <summary>Patches the in-place binaries, which is what replacing the originals does.</summary>
    private void PatchInPlace()
    {
        foreach (string path in DXVKManager.Core.Game.L4D2Targets.GetTargetPaths(gameDirectory))
        {
            DXVKManager.Core.Pe.LaaPatcher.Apply(path);
        }
    }

    /// <summary>Mirrors the current binaries into the staged tree.</summary>
    private void BuildStaged()
    {
        foreach (string path in DXVKManager.Core.Game.L4D2Targets.GetTargetPaths(gameDirectory))
        {
            string staged = PatchService.StagedPath(gameDirectory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
            File.Copy(path, staged, overwrite: true);
        }
    }

    private void PatchStaged()
    {
        foreach (string path in DXVKManager.Core.Game.L4D2Targets.GetTargetPaths(gameDirectory))
        {
            DXVKManager.Core.Pe.LaaPatcher.Apply(PatchService.StagedPath(gameDirectory, path));
        }
    }

    [TestMethod]
    public void StagedModeReadsTheStagedCopies()
    {
        BuildStaged();
        PatchStaged();
        Assert.IsTrue(PatchService.StagingIsCurrent(gameDirectory));

        Assert.AreEqual("patched", PatchService.InspectStatuses(gameDirectory, replaceOriginals: false)[0].ShortState);
        Assert.AreEqual("unpatched", PatchService.InspectStatuses(gameDirectory, replaceOriginals: true)[0].ShortState);
    }

    [TestMethod]
    public void ReplacingTheOriginalsIgnoresTheStagedTree()
    {
        BuildStaged();
        PatchInPlace();
        Assert.IsFalse(PatchService.StagingIsCurrent(gameDirectory));

        // Toggling the checkbox on must not keep reporting the stale staged copies.
        Assert.AreEqual("unpatched", PatchService.InspectStatuses(gameDirectory, replaceOriginals: false)[0].ShortState);
        Assert.AreEqual("patched", PatchService.InspectStatuses(gameDirectory, replaceOriginals: true)[0].ShortState);
    }

    [TestMethod]
    public void StagedModeFallsBackToTheOriginals()
    {
        Assert.AreEqual("unpatched", PatchService.InspectStatuses(gameDirectory, replaceOriginals: false)[0].ShortState);
        Assert.AreEqual("unpatched", PatchService.InspectStatuses(gameDirectory, replaceOriginals: true)[0].ShortState);
    }
}