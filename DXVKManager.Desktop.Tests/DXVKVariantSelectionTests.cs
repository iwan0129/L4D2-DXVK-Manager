using System.IO;
using DXVKManager.Core.Game;
using DXVKManager.Desktop.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DXVKManager.Desktop.Tests;

/// <summary>
/// The "DXVK build" dropdown has to show the build actually installed in the game folder, not the
/// variant the user last picked, while still letting a manual choice survive unrelated refreshes.
/// </summary>
[TestClass]
public class DXVKVariantSelectionTests
{
    private string gameDirectory = null!;

    [TestInitialize]
    public void SetUp()
    {
        gameDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(gameDirectory);
    }

    [TestCleanup]
    public void TearDown() => Directory.Delete(gameDirectory, recursive: true);

    /// <summary>Writes the wrapper and the marker the installer would leave behind.</summary>
    private void WriteInstalled(string version, DXVKVariant variant)
    {
        File.WriteAllBytes(Path.Combine(gameDirectory, DXVKInstaller.DllFileName), new byte[] { 0 });
        File.WriteAllText(Path.Combine(gameDirectory, DXVKInstaller.ConfFileName), DXVKInstaller.ConfText(DXVKVariant.Upstream));
        File.WriteAllText(DXVKInstaller.VersionPath(gameDirectory), DXVKInstaller.MarkerText(version, variant));
    }

    [TestMethod]
    public void SeedsFromTheVariantRecordedInTheMarker()
    {
        WriteInstalled("2.5.1", DXVKVariant.GplAsync);

        DXVKVariantSelection.Selection selection =
            DXVKVariantSelection.Select(DXVKInstaller.Inspect(gameDirectory), DXVKVariant.Upstream.Id, seededVariantId: null);

        Assert.AreEqual(DXVKVariant.GplAsync.Id, selection.VariantId);
        Assert.AreEqual(DXVKVariant.GplAsync.Id, selection.Seeded);
    }

    [TestMethod]
    public void AMarkerWithoutAVariantLineMeansUpstream()
    {
        File.WriteAllBytes(Path.Combine(gameDirectory, DXVKInstaller.DllFileName), new byte[] { 0 });
        File.WriteAllText(DXVKInstaller.VersionPath(gameDirectory), "2.5.1\n");

        DXVKVariantSelection.Selection selection =
            DXVKVariantSelection.Select(DXVKInstaller.Inspect(gameDirectory), DXVKVariant.GplAsync.Id, seededVariantId: null);

        Assert.AreEqual(DXVKVariant.Upstream.Id, selection.VariantId);
        Assert.AreEqual(DXVKVariant.Upstream.Id, selection.Seeded);
    }

    [TestMethod]
    public void AnInstalledWrapperIsNotReSeededOnEveryRefresh()
    {
        WriteInstalled("2.5.1", DXVKVariant.GplAsync);
        DXVKState state = DXVKInstaller.Inspect(gameDirectory);

        // A manual pick persists, so the next refresh must not undo it while the folder is unchanged.
        DXVKVariantSelection.Selection later =
            DXVKVariantSelection.Select(state, DXVKVariant.Upstream.Id, DXVKVariant.GplAsync.Id);

        Assert.AreEqual(DXVKVariant.Upstream.Id, later.VariantId);
        Assert.IsNull(later.Seeded);
    }

    [TestMethod]
    public void AMissingWrapperFallsBackToThePersistedSetting()
    {
        DXVKVariantSelection.Selection selection =
            DXVKVariantSelection.Select(DXVKInstaller.Inspect(gameDirectory), DXVKVariant.GplAsync.Id, DXVKVariant.GplAsync.Id);

        Assert.AreEqual(DXVKVariant.GplAsync.Id, selection.VariantId);
        Assert.IsNull(selection.Seeded);
    }

    [TestMethod]
    public void AnInstallOfAnotherVariantReSeeds()
    {
        WriteInstalled("2.5.1", DXVKVariant.GplAsync);
        DXVKState before = DXVKInstaller.Inspect(gameDirectory);
        DXVKVariantSelection.Selection seeded =
            DXVKVariantSelection.Select(before, DXVKVariant.Upstream.Id, seededVariantId: null);

        WriteInstalled("2.6.0", DXVKVariant.Upstream);
        DXVKVariantSelection.Selection after =
            DXVKVariantSelection.Select(DXVKInstaller.Inspect(gameDirectory), seeded.VariantId, seeded.Seeded);

        Assert.AreEqual(DXVKVariant.Upstream.Id, after.VariantId);
        Assert.AreEqual(DXVKVariant.Upstream.Id, after.Seeded);
    }
}
