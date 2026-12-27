using System.IO;
using System.IO.Compression;
using System.Text;
using DXVKManager.Core.Game;
using DXVKManager.Desktop.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DXVKManager.Desktop.Tests;

/// <summary>
/// Covers the user-level <c>DXVK_FORCE_WINDOWED</c> override: Steam launches the game itself, so the
/// variable has to live in the user environment rather than only on the process the app starts.
/// </summary>
[TestClass]
public class DXVKEnvironmentVariableTests
{
    private const string GplAsyncReleaseJson =
        """{"tag_name":"DXVK-ALL-9.9.0-1","assets":[{"name":"DXVK-ALL-MSVC-Windows-SSE4.2-O1_Oi_Ob3-LTCG-INTEL64.9.9.0-1.zip","browser_download_url":"https://example.invalid/gplasync.zip"}]}""";

    private const string UpstreamReleaseJson = """{"tag_name":"v9.9.0","assets":[]}""";

    [TestMethod]
    public void GplAsyncInstallSetsTheUserEnvironmentVariable()
    {
        string game = CreateGameDirectory();
        UserEnvironmentRecorder recorder = new();
        try
        {
            DXVKResult result = CreateService(recorder, GplAsyncReleaseJson)
                .InstallDXVK(game, DXVKVariant.GplAsync);

            Assert.IsTrue(result.Success, result.Message);
            Assert.IsTrue(recorder.Writes.Contains((DXVKVariant.ForceWindowedEnvironmentVariable, "1")));
            StringAssert.Contains(result.Message, DXVKVariant.ForceWindowedEnvironmentVariable);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void UpstreamInstallClearsTheUserEnvironmentVariable()
    {
        string game = CreateGameDirectory();
        UserEnvironmentRecorder recorder = new();
        try
        {
            DXVKResult result = CreateService(
                    recorder, UpstreamReleaseJson, () => DXVKInstallerTests.BuildArchive(("x32/d3d9.dll", "payload")))
                .InstallDXVK(game, DXVKVariant.Upstream);

            Assert.IsTrue(result.Success, result.Message);
            Assert.IsTrue(recorder.Writes.Contains((DXVKVariant.ForceWindowedEnvironmentVariable, null)));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void RemovingDxvkClearsTheUserEnvironmentVariable()
    {
        string game = CreateGameDirectory();
        UserEnvironmentRecorder recorder = new();
        try
        {
            PatchService service = CreateService(recorder, GplAsyncReleaseJson);
            service.InstallDXVK(game, DXVKVariant.GplAsync);
            recorder.Writes.Clear();

            DXVKResult result = service.RemoveDXVK(game);

            Assert.IsTrue(result.Success, result.Message);
            (string Name, string? Value)[] expected = [(DXVKVariant.ForceWindowedEnvironmentVariable, null)];
            CollectionAssert.AreEqual(expected, recorder.Writes);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void AFailedInstallLeavesTheUserEnvironmentVariableAlone()
    {
        string game = CreateGameDirectory();
        UserEnvironmentRecorder recorder = new();
        try
        {
            // The archive holds no x32 member, so the install fails before anything is written.
            PatchService service = CreateService(recorder, GplAsyncReleaseJson, () => BuildZip(("x64/d3d9.dll", "x64")));
            DXVKResult result = service.InstallDXVK(game, DXVKVariant.GplAsync);

            Assert.IsFalse(result.Success);
            Assert.AreEqual(0, recorder.Writes.Count);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void StartupReappliesTheVariableForAnExistingGplAsyncInstall()
    {
        string game = CreateGameDirectory();
        UserEnvironmentRecorder recorder = new();
        try
        {
            CreateService(recorder, GplAsyncReleaseJson).InstallDXVK(game, DXVKVariant.GplAsync);
            recorder.Writes.Clear();

            CreateService(recorder, GplAsyncReleaseJson).SyncForcedWindowedAtStartup(game);

            Assert.IsTrue(recorder.Writes.Contains((DXVKVariant.ForceWindowedEnvironmentVariable, "1")));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void StartupClearsTheVariableWhenUpstreamIsInstalled()
    {
        string game = CreateGameDirectory();
        UserEnvironmentRecorder recorder = new();
        try
        {
            CreateService(recorder, UpstreamReleaseJson, () => DXVKInstallerTests.BuildArchive(("x32/d3d9.dll", "payload")))
                .InstallDXVK(game, DXVKVariant.Upstream);
            recorder.Writes.Clear();

            CreateService(recorder, UpstreamReleaseJson).SyncForcedWindowedAtStartup(game);

            Assert.IsTrue(recorder.Writes.Contains((DXVKVariant.ForceWindowedEnvironmentVariable, null)));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void StartupLeavesTheVariableAloneWhenNothingIsInstalled()
    {
        string game = CreateGameDirectory();
        UserEnvironmentRecorder recorder = new();
        try
        {
            CreateService(recorder, GplAsyncReleaseJson).SyncForcedWindowedAtStartup(game);

            Assert.AreEqual(0, recorder.Writes.Count);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    private static PatchService CreateService(
        UserEnvironmentRecorder recorder,
        string releaseJson,
        Func<Stream>? archive = null) =>
        new(
            new SettingsService(),
            new DXVKInstaller(
                archive ?? (() => BuildZip(("x32/d3d9.dll", "payload"))),
                releases: new DXVKReleaseResolver(() => releaseJson)),
            recorder.Record);

    private static string CreateGameDirectory()
    {
        string game = Path.Combine(Path.GetTempPath(), "laa-dxvk-env-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "left4dead2.exe"), "image");
        return game;
    }

    /// <summary>Builds the plain zip stream the gplasync fork publishes its wrappers in.</summary>
    private static MemoryStream BuildZip(params (string Name, string Content)[] members)
    {
        MemoryStream zip = new();
        using (ZipArchive archive = new(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string content) in members)
            {
                using Stream stream = archive.CreateEntry(name).Open();
                byte[] payload = Encoding.UTF8.GetBytes(content);
                stream.Write(payload, 0, payload.Length);
            }
        }

        zip.Position = 0;
        return zip;
    }

    private sealed class UserEnvironmentRecorder
    {
        public List<(string Name, string? Value)> Writes { get; } = [];

        public void Record(string name, string? value) => Writes.Add((name, value));
    }
}