using System.IO;
using DxvkManager.Core.Game;
using DxvkManager.Desktop.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DxvkManager.Desktop.Tests;

[TestClass]
public class DxvkDirectoryTests
{
    [TestMethod]
    public void DxvkDirectoryUsesTheGameFolderWhenNoPatchTreeExists()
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
    public void DxvkDirectoryUsesThePatchedTreeWhenAPatchIsInstalled()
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