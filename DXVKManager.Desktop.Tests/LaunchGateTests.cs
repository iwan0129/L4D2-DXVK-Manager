using System.IO;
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