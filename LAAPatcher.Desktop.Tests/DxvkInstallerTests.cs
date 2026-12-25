using System.IO;
using System.Collections.Generic;
using System.IO.Compression;
using LAAPatcher.Core.Archive;
using System.Text;
using LAAPatcher.Core.Game;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LAAPatcher.Desktop.Tests;

[TestClass]
public class DxvkInstallerTests
{
    [TestMethod]
    public void Install_ExtractsTheX32Wrapper_AndWritesTheConfiguration()
    {
        string game = CreateGameDirectory();
        DxvkInstaller installer = CreateInstaller(("x64/d3d9.dll", "x64"), ("x32/d3d9.dll", "x32-payload"), ("dxvk.conf", "shipped"));
        try
        {
            DxvkResult result = installer.Install(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("x32-payload", File.ReadAllText(DxvkInstaller.DllPath(game)));
            Assert.AreEqual(DxvkInstaller.ConfText, File.ReadAllText(DxvkInstaller.ConfPath(game)));

            DxvkState state = DxvkInstaller.Inspect(game);
            Assert.IsTrue(state.Installed);
            Assert.IsTrue(state.ConfInstalled);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void Install_OverwritesAnExistingWrapper()
    {
        string game = CreateGameDirectory();
        File.WriteAllText(DxvkInstaller.DllPath(game), "old");
        try
        {
            DxvkResult result = CreateInstaller(("x32/d3d9.dll", "new")).Install(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("new", File.ReadAllText(DxvkInstaller.DllPath(game)));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void Install_Fails_WhenTheArchiveHasNoX32Member()
    {
        string game = CreateGameDirectory();
        try
        {
            DxvkResult result = CreateInstaller(("x64/d3d9.dll", "x64")).Install(game);

            Assert.IsFalse(result.Success);
            Assert.IsFalse(File.Exists(DxvkInstaller.DllPath(game)));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void Install_Fails_WhenTheGameFolderIsMissing()
    {
        string missing = Path.Combine(Path.GetTempPath(), "laa-dxvk-missing-" + Guid.NewGuid().ToString("N"));
        DxvkResult result = CreateInstaller().Install(missing);

        Assert.IsFalse(result.Success);
        Assert.AreEqual("Game folder not found: " + missing, result.Message);
    }

    [TestMethod]
    public void Remove_DeletesTheWrapperAndTheConfiguration()
    {
        string game = CreateGameDirectory();
        DxvkInstaller installer = CreateInstaller(("x32/d3d9.dll", "x32-payload"));
        try
        {
            installer.Install(game);
            DxvkResult result = DxvkInstaller.Remove(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.IsFalse(File.Exists(DxvkInstaller.DllPath(game)));
            Assert.IsFalse(File.Exists(DxvkInstaller.ConfPath(game)));
            Assert.IsFalse(DxvkInstaller.Inspect(game).Installed);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void Remove_Reports_WhenNothingIsInstalled()
    {
        string game = CreateGameDirectory();
        try
        {
            DxvkResult result = DxvkInstaller.Remove(game);

            Assert.IsFalse(result.Success);
            Assert.AreEqual("DXVK is not installed.", result.Message);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void Inspect_DetectsAPreExistingWrapper()
    {
        string game = CreateGameDirectory();
        File.WriteAllText(DxvkInstaller.DllPath(game), "x32-payload");
        try
        {
            DxvkState state = DxvkInstaller.Inspect(game);

            Assert.IsTrue(state.Installed);
            Assert.IsFalse(state.ConfInstalled);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void ConfText_CarriesTheDocumentedSettings()
    {
        Assert.IsTrue(DxvkInstaller.ConfLines.SequenceEqual(
        [
            "d3d9.maxFrameLatency = 1",
            "d3d9.textureMemory = 1024",
            "d3d9.forceSwapchainMSAA = 2",
            "dxvk.enableNvLowLatency2 = True",
            "d3d9.adapterGroups = True",
        ]));

        StringAssert.Contains(DxvkInstaller.ConfText, "d3d9.maxFrameLatency = 1");
    }

    [TestMethod]
    public void Install_FindsTheWrapper_BeneathTheReleaseFolderPrefix()
    {
        // The published dxvk-<version>.tar.gz prefixes every entry with the release folder.
        string game = CreateGameDirectory();
        DxvkInstaller installer = CreateInstaller(("dxvk-3.2.1/x32/d3d9.dll", "prefixed-payload"));
        try
        {
            DxvkResult result = installer.Install(game);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("prefixed-payload", File.ReadAllText(DxvkInstaller.DllPath(game)));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public void CopyWithProgress_ReportsBytesAfterEveryChunk()
    {
        byte[] payload = new byte[DxvkInstaller.ChunkSize * 3 + 17];
        new Random(7).NextBytes(payload);
        var received = new List<PatchProgress>();
        var collector = new CollectingProgress(received);
        using var body = new MemoryStream(payload);
        using var destination = new MemoryStream();

        long copied = DxvkInstaller.CopyWithProgress(body, destination, payload.Length, collector);

        Assert.AreEqual(payload.Length, copied);
        Assert.AreEqual(payload.Length, destination.Length);
        Assert.AreEqual(4, received.Count, "one report per chunk plus the trailing partial chunk");
        for (int i = 0; i < received.Count; i++)
        {
            Assert.AreEqual((i + 1) * DxvkInstaller.ChunkSize > payload.Length ? payload.Length : (i + 1) * DxvkInstaller.ChunkSize, received[i].Completed);
            Assert.AreEqual(payload.Length, received[i].Total);
        }

        StringAssert.Contains(received[^1].Label, "100%");
        StringAssert.StartsWith(received[^1].Phase, "Downloading DXVK");
    }

    [TestMethod]
    public void CopyWithProgress_Fails_WhenTheSourceStalls()
    {
        var collector = new CollectingProgress([]);
        using var body = new StallStream();
        using var destination = new MemoryStream();

        IOException? failure = null;
        try
        {
            DxvkInstaller.CopyWithProgress(body, destination, 1024, collector, TimeSpan.FromMilliseconds(50));
        }
        catch (IOException exception)
        {
            failure = exception;
        }

        Assert.IsNotNull(failure, "a stalled source should fail the copy");
        StringAssert.Contains(failure.Message, "stalled");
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
    private sealed class CollectingProgress : IProgress<PatchProgress>
    {
        private readonly List<PatchProgress> received;

        public CollectingProgress(List<PatchProgress> received) => this.received = received;

        public void Report(PatchProgress value) => received.Add(value);
    }

    private static DxvkInstaller CreateInstaller(params (string Name, string Content)[] members) =>
        new(() => BuildArchive(members));

    private static string CreateGameDirectory()
    {
        string game = Path.Combine(Path.GetTempPath(), "laa-dxvk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "left4dead2.exe"), "image");
        return game;
    }

    /// <summary>Builds a gzip-compressed tar stream holding the given members.</summary>
    private static MemoryStream BuildArchive(params (string Name, string Content)[] members)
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