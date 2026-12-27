using System.IO;
using DXVKManager.Core.Game;
using DXVKManager.Desktop.Services;

namespace DXVKManager.Desktop.Tests;

[TestClass]
public class LaunchGateTests
{
    [TestMethod]
    public void CanLaunchRequiresAGameDirectory()
    {
        Assert.IsFalse(PatchService.CanLaunch(null, replaceOriginals: true, staged: true));
        Assert.IsFalse(PatchService.CanLaunch(null, replaceOriginals: false, staged: true));
    }

    [TestMethod]
    public void CanLaunchWithReplacedOriginalsDoesNotRequireAStagedTree()
    {
        Assert.IsTrue(PatchService.CanLaunch(@"C:\games\L4D2", replaceOriginals: true, staged: false));
    }

    [TestMethod]
    public void CanLaunchWithFolderVariantRequiresACurrentStagedTree()
    {
        Assert.IsFalse(PatchService.CanLaunch(@"C:\games\L4D2", replaceOriginals: false, staged: false));
        Assert.IsTrue(PatchService.CanLaunch(@"C:\games\L4D2", replaceOriginals: false, staged: true));
    }

    [TestMethod]
    public void LaunchNeedsBuildIsFalseWhenOriginalsAreReplaced()
    {
        Assert.IsFalse(PatchService.LaunchNeedsBuild(null, replaceOriginals: true));
        Assert.IsFalse(PatchService.LaunchNeedsBuild(@"C:\games\L4D2", replaceOriginals: true));
    }

    [TestMethod]
    public void LaunchTargetRunsThePatchedGameFileWhenOriginalsAreReplaced()
    {
        (string exe, string workingDirectory) = PatchService.LaunchTarget(@"C:\games\L4D2", replaceOriginals: true);

        Assert.AreEqual(@"C:\games\L4D2\left4dead2.exe", exe);
        Assert.AreEqual(@"C:\games\L4D2", workingDirectory);
    }

    [TestMethod]
    public void LaunchTargetRunsTheStagedCopyWhenOriginalsAreLeftInPlace()
    {
        (string exe, string workingDirectory) = PatchService.LaunchTarget(@"C:\games\L4D2", replaceOriginals: false);

        Assert.AreEqual(Path.Combine(@"C:\games\L4D2", PatchService.StagingFolderName, "left4dead2.exe"), exe);
        Assert.AreEqual(Path.Combine(@"C:\games\L4D2", PatchService.StagingFolderName), workingDirectory);
    }

    [TestMethod]
    public void DXVKDirectoryIgnoresALeftoverStagedTreeWhenOriginalsAreReplaced()
    {
        string game = Path.Combine(Path.GetTempPath(), "laa-dxvk-inplace", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(game, PatchService.StagingFolderName));
        try
        {
            Assert.AreEqual(Path.Combine(game, PatchService.StagingFolderName), PatchService.DXVKDirectory(game));
            Assert.AreEqual(game, PatchService.DXVKDirectory(game, replaceOriginals: true));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void GplAsyncLaunchForcesTheSwapChainWindowed()
    {
        IReadOnlyDictionary<string, string> environment = PatchService.LaunchEnvironment(DXVKVariant.GplAsync.Id);

        Assert.AreEqual("1", environment[DXVKVariant.ForceWindowedEnvironmentVariable]);
    }

    [TestMethod]
    public void UpstreamLaunchLeavesTheEnvironmentUntouched()
    {
        Assert.IsFalse(PatchService.LaunchEnvironment(DXVKVariant.Upstream.Id).ContainsKey(DXVKVariant.ForceWindowedEnvironmentVariable));
        Assert.IsFalse(PatchService.LaunchEnvironment(string.Empty).ContainsKey(DXVKVariant.ForceWindowedEnvironmentVariable));
        Assert.IsFalse(PatchService.LaunchEnvironment("no-such-variant").ContainsKey(DXVKVariant.ForceWindowedEnvironmentVariable));
    }

    [TestMethod]
    public void LaunchNeedsBuildFallsBackToStagingStateForTheFolderVariant()
    {
        string game = Path.Combine(Path.GetTempPath(), "laa-launch-gate", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(game);
        try
        {
            Assert.IsTrue(PatchService.LaunchNeedsBuild(game, replaceOriginals: false));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }
}