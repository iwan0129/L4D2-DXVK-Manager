using System.IO;
using System.Collections.Generic;
using System.Net.Http;
using System.IO.Compression;
using DXVKManager.Core.Archive;
using System.Text;
using DXVKManager.Core.Game;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DXVKManager.Desktop.Tests;

[TestClass]
public class DXVKInstallerTests
{
    [TestMethod]
    public async Task InstallExtractsTheX32WrapperAndWritesTheConfiguration()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = CreateInstaller(("x64/d3d9.dll", "x64"), ("x32/d3d9.dll", "x32-payload"), ("dxvk.conf", "shipped"));
        try
        {
            DXVKResult result = await installer.InstallAsync(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("x32-payload", File.ReadAllText(DXVKInstaller.DllPath(game)));
            Assert.AreEqual(DXVKInstaller.ConfText(DXVKVariant.Upstream), File.ReadAllText(DXVKInstaller.ConfPath(game)));

            DXVKState state = DXVKInstaller.Inspect(game);
            Assert.IsTrue(state.Installed);
            Assert.IsTrue(state.ConfInstalled);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task InstallOverwritesAnExistingWrapper()
    {
        string game = CreateGameDirectory();
        File.WriteAllText(DXVKInstaller.DllPath(game), "old");
        try
        {
            DXVKResult result = await CreateInstaller(("x32/d3d9.dll", "new")).InstallAsync(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("new", File.ReadAllText(DXVKInstaller.DllPath(game)));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task InstallFailsWhenTheArchiveHasNoX32Member()
    {
        string game = CreateGameDirectory();
        try
        {
            DXVKResult result = await CreateInstaller(("x64/d3d9.dll", "x64")).InstallAsync(game);

            Assert.IsFalse(result.Success);
            Assert.IsFalse(File.Exists(DXVKInstaller.DllPath(game)));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task InstallFailsWhenTheGameFolderIsMissing()
    {
        string missing = Path.Combine(Path.GetTempPath(), "laa-dxvk-missing-" + Guid.NewGuid().ToString("N"));
        DXVKResult result = await CreateInstaller().InstallAsync(missing);

        Assert.IsFalse(result.Success);
        Assert.AreEqual("Game folder not found: " + missing, result.Message);
    }

    [TestMethod]
    public async Task CheckUpdateReportsAnUpdateWhenNothingIsInstalled()
    {
        string game = CreateGameDirectory();
        try
        {
            DXVKUpdateState state = await CreateInstaller("""{"tag_name":"v2.0.0","assets":[]}""").CheckUpdateAsync(game);

            Assert.IsFalse(state.Installed);
            Assert.IsTrue(state.UpdateAvailable);
            Assert.AreEqual("2.0.0", state.LatestVersion);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task CheckUpdateReportsAnUpdateWhenTheReleaseIsNewer()
    {
        string game = CreateGameDirectory();
        try
        {
            await CreateInstaller("""{"tag_name":"v1.10.2","assets":[]}""", ("x32/d3d9.dll", "payload")).InstallAsync(game);
            DXVKUpdateState state = await CreateInstaller("""{"tag_name":"v1.10.3","assets":[]}""").CheckUpdateAsync(game);

            Assert.IsTrue(state.Installed);
            Assert.AreEqual("1.10.2", state.InstalledVersion);
            Assert.IsTrue(state.UpdateAvailable);
            StringAssert.Contains(state.Message, "newer than");
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task CheckUpdateReportsNoUpdateWhenTheInstalledVersionIsCurrent()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = CreateInstaller("""{"tag_name":"v1.10.2","assets":[]}""", ("x32/d3d9.dll", "payload"));
        try
        {
            await installer.InstallAsync(game);
            DXVKUpdateState state = await installer.CheckUpdateAsync(game);

            Assert.IsFalse(state.UpdateAvailable);
            StringAssert.Contains(state.Message, "newest available");
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task CheckUpdateNeverOffersADowngrade()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = CreateInstaller("""{"tag_name":"v1.9.0","assets":[]}""", ("x32/d3d9.dll", "payload"));
        try
        {
            await installer.InstallAsync(game);
            File.WriteAllText(DXVKInstaller.VersionPath(game), "2.4.0");
            DXVKUpdateState state = await installer.CheckUpdateAsync(game);

            Assert.IsTrue(state.Installed);
            Assert.IsFalse(state.UpdateAvailable);
            Assert.AreEqual("2.4.0", state.InstalledVersion);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task CheckUpdateTreatsAnUnreadableMarkerAsTheOldestVersion()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = CreateInstaller("""{"tag_name":"v1.10.2","assets":[]}""", ("x32/d3d9.dll", "payload"));
        try
        {
            await installer.InstallAsync(game);
            File.WriteAllText(DXVKInstaller.VersionPath(game), "hand-rolled");
            DXVKUpdateState state = await installer.CheckUpdateAsync(game);

            Assert.IsTrue(state.UpdateAvailable);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task CheckUpdateReportsNoUpdateWhenTheFolderIsMissing()
    {
        string missing = Path.Combine(Path.GetTempPath(), "laa-dxvk-missing-" + Guid.NewGuid().ToString("N"));

        DXVKUpdateState state = await CreateInstaller().CheckUpdateAsync(missing);

        Assert.IsFalse(state.UpdateAvailable);
        Assert.IsNull(state.LatestVersion);
    }

    [TestMethod]
    public async Task RemoveDeletesTheWrapperAndTheConfiguration()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = CreateInstaller(("x32/d3d9.dll", "x32-payload"));
        try
        {
            await installer.InstallAsync(game);
            DXVKResult result = DXVKInstaller.Remove(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.IsFalse(File.Exists(DXVKInstaller.DllPath(game)));
            Assert.IsFalse(File.Exists(DXVKInstaller.ConfPath(game)));
            Assert.IsFalse(DXVKInstaller.Inspect(game).Installed);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void RemoveReportsWhenNothingIsInstalled()
    {
        string game = CreateGameDirectory();
        try
        {
            DXVKResult result = DXVKInstaller.Remove(game);

            Assert.IsFalse(result.Success);
            Assert.AreEqual("DXVK is not installed.", result.Message);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void InspectDetectsAPreExistingWrapper()
    {
        string game = CreateGameDirectory();
        File.WriteAllText(DXVKInstaller.DllPath(game), "x32-payload");
        try
        {
            DXVKState state = DXVKInstaller.Inspect(game);

            Assert.IsTrue(state.Installed);
            Assert.IsFalse(state.ConfInstalled);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void ConfTextCarriesTheDocumentedSettings()
    {
        Assert.IsTrue(DXVKInstaller.ConfLines.SequenceEqual(
        [
            "d3d9.maxFrameLatency = 1",
            "dxvk.enableNvLowLatency2 = True",
            "d3d9.adapterGroups = True",
        ]));

        StringAssert.Contains(DXVKInstaller.ConfText(DXVKVariant.Upstream), "d3d9.maxFrameLatency = 1");
    }

    [TestMethod]
    public void GplAsyncConfDisablesFullscreenStateExchange()
    {
        Assert.IsTrue(DXVKVariant.GplAsync.ConfLines.SequenceEqual(
        [
            "d3d9.maxFrameLatency = 1",
            "dxvk.enableNvLowLatency2 = True",
            "d3d9.adapterGroups = True",
            "dxvk.allowFse = False",
        ]));

        Assert.AreEqual(
            "d3d9.maxFrameLatency = 1" + Environment.NewLine +
            "dxvk.enableNvLowLatency2 = True" + Environment.NewLine +
            "d3d9.adapterGroups = True" + Environment.NewLine +
            "dxvk.allowFse = False" + Environment.NewLine,
            DXVKInstaller.ConfText(DXVKVariant.GplAsync));
    }

    [TestMethod]
    public void UpstreamConfKeepsTheSharedSettingsOnly()
    {
        Assert.IsTrue(DXVKVariant.Upstream.ConfLines.SequenceEqual(DXVKInstaller.BaseConfLines));
        Assert.IsFalse(DXVKInstaller.ConfText(DXVKVariant.Upstream).Contains("dxvk.allowFse"));

        // An unknown or empty id must not pick up the fork's extra key either.
        Assert.IsFalse(DXVKInstaller.ConfText(DXVKVariant.FromId("no-such-variant")).Contains("dxvk.allowFse"));
    }

    [TestMethod]
    public async Task InstallFindsTheWrapperBeneathTheReleaseFolderPrefix()
    {
        // The published dxvk-<version>.tar.gz prefixes every entry with the release folder.
        string game = CreateGameDirectory();
        DXVKInstaller installer = CreateInstaller(("dxvk-3.2.1/x32/d3d9.dll", "prefixed-payload"));
        try
        {
            DXVKResult result = await installer.InstallAsync(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("prefixed-payload", File.ReadAllText(DXVKInstaller.DllPath(game)));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task CopyWithProgressReportsBytesAfterEveryChunk()
    {
        byte[] payload = new byte[DXVKInstaller.ChunkSize * 3 + 17];
        new Random(7).NextBytes(payload);
        var received = new List<PatchProgress>();
        var collector = new CollectingProgress(received);
        using var body = new MemoryStream(payload);
        using var destination = new MemoryStream();

        long copied = await DXVKInstaller.CopyWithProgressAsync(body, destination, payload.Length, collector);

        Assert.AreEqual(payload.Length, copied);
        Assert.AreEqual(payload.Length, destination.Length);
        Assert.AreEqual(4, received.Count, "one report per chunk plus the trailing partial chunk");
        for (int i = 0; i < received.Count; i++)
        {
            Assert.AreEqual((i + 1) * DXVKInstaller.ChunkSize > payload.Length ? payload.Length : (i + 1) * DXVKInstaller.ChunkSize, received[i].Completed);
            Assert.AreEqual(payload.Length, received[i].Total);
        }

        StringAssert.Contains(received[^1].Label, "100%");
        StringAssert.StartsWith(received[^1].Phase, "Downloading DXVK");
    }

    [TestMethod]
    public async Task CopyWithProgressAsyncCopiesEveryByteAndReportsProgress()
    {
        byte[] payload = new byte[DXVKInstaller.ChunkSize * 3 + 17];
        new Random(7).NextBytes(payload);
        var reports = new List<PatchProgress>();
        using var body = new MemoryStream(payload);
        using var destination = new MemoryStream();

        long copied = await DXVKInstaller.CopyWithProgressAsync(
            body, destination, payload.Length, new CollectingProgress(reports));

        Assert.AreEqual(payload.Length, copied);
        Assert.AreEqual(payload.Length, destination.Length);
        CollectionAssert.AreEqual(payload, destination.ToArray());
        Assert.AreEqual(4, reports.Count, "one report per chunk plus the final one");
        Assert.AreEqual(payload.Length, reports[^1].Completed);
    }

    [TestMethod]
    public async Task CopyWithProgressAsyncFailsWhenTheSourceStalls()
    {
        using var body = new StallStream();
        using var destination = new MemoryStream();

        IOException? failure = null;
        try
        {
            await DXVKInstaller.CopyWithProgressAsync(
                body, destination, 1024, new CollectingProgress([]), TimeSpan.FromMilliseconds(50));
        }
        catch (IOException exception)
        {
            failure = exception;
        }

        Assert.IsNotNull(failure, "a stalled source should fail the copy");
        StringAssert.Contains(failure.Message, "stalled");
    }

    [TestMethod]
    public async Task CopyWithProgressAsyncStopsOnCancellation()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        using var body = new MemoryStream(new byte[DXVKInstaller.ChunkSize * 4]);
        using var destination = new MemoryStream();

        try
        {
            await DXVKInstaller.CopyWithProgressAsync(
                body, destination, body.Length, new CollectingProgress([]), cancellationToken: cancelled.Token);
            Assert.Fail("a cancelled token should abort the copy");
        }
        catch (OperationCanceledException)
        {
            // expected
        }
    }

    [TestMethod]
    public async Task InstallAsyncWritesTheDllConfAndVersion()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = CreateInstaller("""{"tag_name":"v1.10.2","assets":[]}""", ("x32/d3d9.dll", "payload"));

        try
        {
            DXVKResult result = await installer.InstallAsync(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("payload", File.ReadAllText(DXVKInstaller.DllPath(game)));
            Assert.AreEqual(DXVKInstaller.ConfText(null), File.ReadAllText(DXVKInstaller.ConfPath(game)));
            Assert.AreEqual("1.10.2", File.ReadAllText(DXVKInstaller.VersionPath(game)).Trim());
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task CheckUpdateAsyncReportsTheLatestRelease()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = CreateInstaller("""{"tag_name":"v2.0.0","assets":[]}""");

        try
        {
            DXVKUpdateState state = await installer.CheckUpdateAsync(game);

            Assert.IsTrue(state.UpdateAvailable);
            Assert.AreEqual("2.0.0", state.LatestVersion);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task InstallAsyncStopsOnCancellation()
    {
        string game = CreateGameDirectory();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        DXVKInstaller installer = CreateInstaller(("x32/d3d9.dll", "payload"));

        try
        {
            try
            {
                await installer.InstallAsync(game, cancellationToken: cancelled.Token);
                Assert.Fail("a cancelled token should abort the install");
            }
            catch (OperationCanceledException)
            {
                // expected
            }
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task CopyWithProgressFailsWhenTheSourceStalls()
    {
        var collector = new CollectingProgress([]);
        using var body = new StallStream();
        using var destination = new MemoryStream();

        IOException? failure = null;
        try
        {
            await DXVKInstaller.CopyWithProgressAsync(body, destination, 1024, collector, TimeSpan.FromMilliseconds(50));
        }
        catch (IOException exception)
        {
            failure = exception;
        }

        Assert.IsNotNull(failure, "a stalled source should fail the copy");
        StringAssert.Contains(failure.Message, "stalled");
    }

    [TestMethod]
    public async Task InstallUsesTheNewestReleaseWhenTheApiIsReachable()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = CreateInstaller(
            """{"tag_name":"v9.9.0","assets":[]}""",
            ("dxvk-9.9.0/x32/d3d9.dll", "newest"));
        try
        {
            DXVKResult result = await installer.InstallAsync(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("newest", File.ReadAllText(DXVKInstaller.DllPath(game)));
            Assert.AreEqual("9.9.0", File.ReadAllText(DXVKInstaller.VersionPath(game)).Trim());
            StringAssert.Contains(result.Message, "9.9.0");
            StringAssert.Contains(result.Message, "latest release");
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task InstallFallsBackToThePinnedVersionWhenTheApiFails()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = new(
            () => BuildArchive(("x32/d3d9.dll", "pinned")),
            version: "3.2.1",
            releases: new DXVKReleaseResolver(() => throw new HttpRequestException("offline")));
        try
        {
            DXVKResult result = await installer.InstallAsync(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("pinned", File.ReadAllText(DXVKInstaller.DllPath(game)));
            Assert.AreEqual("3.2.1", File.ReadAllText(DXVKInstaller.VersionPath(game)).Trim());
            StringAssert.Contains(result.Message, "pinned fallback release v3.2.1");
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task InstallNeverDowngradesAnExistingInstall()
    {
        string game = CreateGameDirectory();
        File.WriteAllText(DXVKInstaller.VersionPath(game), "2.4\n");
        DXVKInstaller installer = CreateInstaller(
            """{"tag_name":"v1.10.2","assets":[]}""",
            ("dxvk-1.10.2/x32/d3d9.dll", "older-than-installed"));
        try
        {
            DXVKResult result = await installer.InstallAsync(game);

            Assert.IsTrue(result.Success, result.Message);
            StringAssert.Contains(result.Message, "not newer");
            Assert.IsFalse(File.Exists(DXVKInstaller.DllPath(game)), "the wrapper must be left untouched");
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task InstallUpgradesAnOlderInstall()
    {
        string game = CreateGameDirectory();
        File.WriteAllText(DXVKInstaller.VersionPath(game), "1.10.2\n");
        File.WriteAllText(DXVKInstaller.DllPath(game), "older-than-installed");
        DXVKInstaller installer = CreateInstaller(
            """{"tag_name":"v1.10.3","assets":[]}""",
            ("dxvk-1.10.3/x32/d3d9.dll", "newer"));
        try
        {
            DXVKResult result = await installer.InstallAsync(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("newer", File.ReadAllText(DXVKInstaller.DllPath(game)));
            Assert.AreEqual("1.10.3", File.ReadAllText(DXVKInstaller.VersionPath(game)).Trim());
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task RemoveAlsoDeletesTheVersionMarker()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = CreateInstaller(("x32/d3d9.dll", "payload"));
        try
        {
            await installer.InstallAsync(game);
            DXVKResult result = DXVKInstaller.Remove(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.IsFalse(File.Exists(DXVKInstaller.VersionPath(game)));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task InstallLogsEveryStepWhenALogSinkIsSupplied()
    {
        string game = CreateGameDirectory();
        var lines = new List<string>();
        DXVKInstaller installer = new(
            () => BuildArchive(("x32/d3d9.dll", "payload")),
            releases: new DXVKReleaseResolver(() => """{"tag_name":"v2.0.0","assets":[]}""", log: lines.Add),
            log: lines.Add);
        try
        {
            await installer.InstallAsync(game);

            StringAssert.Contains(string.Join("\n", lines), "dxvk release lookup: newest upstream is v2.0.0");
            StringAssert.Contains(string.Join("\n", lines), "dxvk install start");
            StringAssert.Contains(string.Join("\n", lines), "dxvk installed upstream v2.0.0");
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    /// <summary>A readable stream that never delivers data, standing in for a stalled connection.</summary>
    private sealed class StallStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(Task.Delay(Timeout.Infinite, cancellationToken).ContinueWith(_ => 0, cancellationToken));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Records progress synchronously; <see cref="Progress{T}"/> would post to the thread pool.</summary>

    private static DXVKInstaller CreateInstaller(params (string Name, string Content)[] members) =>
        new(() => BuildArchive(members));

    private static DXVKInstaller CreateInstaller(string releaseJson, params (string Name, string Content)[] members) =>
        new(() => BuildArchive(members), releases: new DXVKReleaseResolver(() => releaseJson));

    private static string CreateGameDirectory()
    {
        string game = Path.Combine(Path.GetTempPath(), "laa-dxvk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "left4dead2.exe"), "image");
        return game;
    }

    /// <summary>Builds a gzip-compressed tar stream holding the given members.</summary>
    internal static MemoryStream BuildArchive(params (string Name, string Content)[] members)
    {
        MemoryStream tar = new();
        foreach ((string name, string content) in members)
        {
            byte[] payload = Encoding.UTF8.GetBytes(content);
            tar.Write(Header(name, payload.Length, '0'));
            tar.Write(payload);
            int padding = (TarArchive.BlockSize - payload.Length % TarArchive.BlockSize) % TarArchive.BlockSize;
            tar.Write(new byte[padding]);
        }

        tar.Write(new byte[TarArchive.BlockSize * 2]);
        tar.Position = 0;

        MemoryStream gzip = new();
        using (GZipStream compressor = new(gzip, CompressionMode.Compress, leaveOpen: true))
        {
            tar.CopyTo(compressor);
        }

        gzip.Position = 0;
        return gzip;
    }

    private static byte[] Header(string name, long size, char typeFlag)
    {
        byte[] header = new byte[TarArchive.BlockSize];
        Encoding.ASCII.GetBytes(name).CopyTo(header, 0);
        CopyOctal(size, header, 124, 12);
        CopyOctal(0b110_101_101, header, 100, 8); // mode
        CopyOctal(0, header, 108, 8);             // uid
        CopyOctal(0, header, 116, 8);             // gid
        header[156] = (byte)typeFlag;
        Encoding.ASCII.GetBytes("ustar\0").CopyTo(header, 257);
        Encoding.ASCII.GetBytes("00").CopyTo(header, 263);
        return header;
    }

    private static void CopyOctal(long value, byte[] header, int offset, int length)
    {
        string text = Convert.ToString(value, 8).PadLeft(length - 1, '0');
        Encoding.ASCII.GetBytes(text).CopyTo(header, offset);
        header[offset + length - 1] = 0;
    }
}