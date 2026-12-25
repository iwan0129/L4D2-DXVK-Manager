using System.IO;
using DXVKManager.Core.Game;
using DXVKManager.Desktop.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DXVKManager.Desktop.Tests;

[TestClass]
public class DXVKDirectoryTests
{
    [TestMethod]
    public void DXVKDirectoryUsesTheGameFolderWhenNoPatchTreeExists()
    {
        string game = Path.Combine(Path.GetTempPath(), "laa-dxvk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(game);

        try
        {
            Assert.AreEqual(game, PatchService.DXVKDirectory(game));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void DXVKDirectoryUsesThePatchedTreeWhenAPatchIsInstalled()
    {
        string game = Path.Combine(Path.GetTempPath(), "laa-dxvk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(game, PatchService.StagingFolderName));

        try
        {
            Assert.AreEqual(
                Path.Combine(game, PatchService.StagingFolderName),
                PatchService.DXVKDirectory(game));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }
}