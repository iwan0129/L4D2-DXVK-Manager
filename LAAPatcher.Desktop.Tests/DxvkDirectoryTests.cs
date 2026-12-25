using System.IO;
using LAAPatcher.Core.Game;
using LAAPatcher.Desktop.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LAAPatcher.Desktop.Tests;

[TestClass]
public class DxvkDirectoryTests
{
    [TestMethod]
    public void DxvkDirectory_UsesTheGameFolder_WhenNoPatchTreeExists()
    {
        string game = Path.Combine(Path.GetTempPath(), "laa-dxvk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(game);

        try
        {
            Assert.AreEqual(game, PatchService.DxvkDirectory(game));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void DxvkDirectory_UsesThePatchedTree_WhenAPatchIsInstalled()
    {
        string game = Path.Combine(Path.GetTempPath(), "laa-dxvk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(game, PatchService.StagingFolderName));

        try
        {
            Assert.AreEqual(
                Path.Combine(game, PatchService.StagingFolderName),
                PatchService.DxvkDirectory(game));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }
}