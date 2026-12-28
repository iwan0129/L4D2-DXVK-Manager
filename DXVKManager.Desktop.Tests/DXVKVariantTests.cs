using System.IO;
using System.IO.Compression;
using System.Text;
using DXVKManager.Core.Archive;
using DXVKManager.Core.Game;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DXVKManager.Desktop.Tests;

/// <summary>
/// Covers the second DXVK variant: the gplasync fork's release shape, its zip packaging, the version
/// marker that records which variant is installed, and the rule that switching variant is never
/// treated as a downgrade.
/// </summary>
[TestClass]
public class DXVKVariantTests
{
    /// <summary>The real asset list of Digger1955/dxvk-all release DXVK-ALL-2.6.10-1.</summary>
    private const string GplAsyncRelease = """
    {
      "tag_name": "DXVK-ALL-2.6.10-1",
      "assets": [
        { "name": "dxvk.conf", "browser_download_url": "https://x/dxvk.conf" },
        { "name": "DXVK-ALL-2.6.10-1_Source.Code.zip", "browser_download_url": "https://x/source.zip" },
        { "name": "DXVK.Native-ALL-2.6.10-1.tar.gz", "browser_download_url": "https://x/native.tar.gz" },
        { "name": "DXVK-ALL-MSVC-Windows-AMD64.2.6.10-1.zip", "browser_download_url": "https://x/amd64.zip" },
        { "name": "DXVK-ALL-GCC-WinMacLinux-SSE4.2.2.6.10-1.zip", "browser_download_url": "https://x/gcc.zip" },
        { "name": "DXVK-ALL-MSVC-Windows-SSE4.2-O1_Oi_Ob3-LTCG-INTEL64.2.6.10-1.zip", "browser_download_url": "https://x/intel64.zip" }
      ]
    }
    """;

    [TestMethod]
    public void FromIdFallsBackToUpstreamForUnknownOrMissingValues()
    {
        Assert.AreEqual(DXVKVariant.Upstream, DXVKVariant.FromId(null));
        Assert.AreEqual(DXVKVariant.Upstream, DXVKVariant.FromId(string.Empty));
        Assert.AreEqual(DXVKVariant.Upstream, DXVKVariant.FromId("no-such-variant"));
        Assert.AreEqual(DXVKVariant.GplAsync, DXVKVariant.FromId("gplasync"));
        Assert.AreEqual(DXVKVariant.GplAsync, DXVKVariant.FromId("GPLASYNC"));
    }

    [TestMethod]
    public void GplAsyncReadsTheVersionOutOfATaggedRelease()
    {
        Assert.AreEqual("2.6.10", DXVKVariant.GplAsync.VersionFromTag("DXVK-ALL-2.6.10-1"));
        Assert.AreEqual(string.Empty, DXVKVariant.GplAsync.VersionFromTag("DXVK-ALL"));
        Assert.AreEqual(string.Empty, DXVKVariant.GplAsync.VersionFromTag(null));
    }

    [TestMethod]
    public void GplAsyncPicksTheWindowsArchiveThatCarriesAnX32Wrapper()
    {
        DXVKReleaseInfo? release = DXVKVariant.GplAsync.ParseRelease(GplAsyncRelease);

        Assert.IsNotNull(release);
        Assert.AreEqual("2.6.10", release.Version);
        Assert.AreEqual("https://x/intel64.zip", release.ArchiveUrl);
        StringAssert.Contains(release.Source, "INTEL64");
    }

    [TestMethod]
    public void GplAsyncFallsBackWhenNoWindowsArchiveQualifies()
    {
        Assert.IsNull(DXVKVariant.GplAsync.ParseRelease("""{"tag_name":"DXVK-ALL-2.6.10-1","assets":[]}"""));
    }

    [TestMethod]
    public void GplAsyncBuildsThePinnedFallbackUrl()
    {
        Assert.AreEqual(
            "https://github.com/Digger1955/dxvk-all/releases/download/" +
            "DXVK-ALL-2.6.10-1/DXVK-ALL-MSVC-Windows-SSE4.2-O1_Oi_Ob3-LTCG-INTEL64.2.6.10-1.zip",
            DXVKVariant.GplAsync.DownloadUrl("2.6.10"));
    }

    [TestMethod]
    public void ZipExtractionFindsTheMemberThroughALeadingFolder()
    {
        string temp = Path.Combine(Path.GetTempPath(), "laa-zip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using MemoryStream zip = BuildZip(("dxvk-2.6.10/x32/d3d9.dll", "gplasync-x32"), ("dxvk-2.6.10/x64/d3d9.dll", "x64"));
            string? extracted = DXVKManager.Core.Archive.ZipArchive.ExtractMember(zip, "x32/d3d9.dll", temp);

            Assert.IsNotNull(extracted);
            Assert.AreEqual("gplasync-x32", File.ReadAllText(extracted!));
            Assert.AreEqual(1, Directory.GetFiles(temp).Length, "only the requested member is written");
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [TestMethod]
    public void ZipExtractionReturnsNullWhenTheMemberIsAbsent()
    {
        string temp = Path.Combine(Path.GetTempPath(), "laa-zip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using MemoryStream zip = BuildZip(("x64/d3d9.dll", "x64"));

            Assert.IsNull(DXVKManager.Core.Archive.ZipArchive.ExtractMember(zip, "x32/d3d9.dll", temp));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [TestMethod]
    public async Task InstallingGplAsyncRecordsTheVariantBesideTheVersion()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = new(
            () => BuildZip(("dxvk-2.6.10/x32/d3d9.dll", "gplasync")),
            releases: new DXVKReleaseResolver(() => GplAsyncRelease));
        try
        {
            DXVKResult result = await installer.InstallAsync(game, DXVKVariant.GplAsync);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("gplasync", File.ReadAllText(DXVKInstaller.DllPath(game)));
            StringAssert.Contains(result.Message, "DXVK-ALL (gplasync)");

            string[] marker = File.ReadAllLines(DXVKInstaller.VersionPath(game));
            Assert.AreEqual("2.6.10", marker[0]);
            Assert.AreEqual("gplasync", marker[1]);
            Assert.AreEqual("gplasync", DXVKInstaller.Inspect(game).InstalledVariant);
            Assert.IsTrue(File.ReadAllText(DXVKInstaller.ConfPath(game)).Contains("dxvk.allowFse = False"));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task UpstreamInstallsKeepTheirSingleLineMarker()
    {
        string game = CreateGameDirectory();
        DXVKInstaller installer = new(
            () => BuildTar(("x32/d3d9.dll", "upstream")),
            releases: new DXVKReleaseResolver(() => """{"tag_name":"v3.2.1","assets":[]}"""));
        try
        {
            await installer.InstallAsync(game);

            Assert.AreEqual("3.2.1\n", File.ReadAllText(DXVKInstaller.VersionPath(game)));
            Assert.AreEqual("upstream", DXVKInstaller.Inspect(game).InstalledVariant);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task SwitchingToGplAsyncIsNotBlockedByALowerVersion()
    {
        string game = CreateGameDirectory();
        File.WriteAllText(DXVKInstaller.VersionPath(game), "3.2.1\n");
        File.WriteAllText(DXVKInstaller.DllPath(game), "upstream");
        DXVKInstaller installer = new(
            () => BuildZip(("x32/d3d9.dll", "gplasync")),
            releases: new DXVKReleaseResolver(() => GplAsyncRelease));
        try
        {
            DXVKResult result = await installer.InstallAsync(game, DXVKVariant.GplAsync);

            Assert.IsTrue(result.Success, result.Message);
            Assert.AreEqual("gplasync", File.ReadAllText(DXVKInstaller.DllPath(game)));
            Assert.AreEqual("gplasync", File.ReadAllLines(DXVKInstaller.VersionPath(game))[1]);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [TestMethod]
    public async Task CheckUpdateReportsAVariantSwitchRatherThanAnUpgrade()
    {
        string game = CreateGameDirectory();
        File.WriteAllText(DXVKInstaller.DllPath(game), "upstream");
        File.WriteAllText(DXVKInstaller.VersionPath(game), "3.2.1\nupstream\n");
        DXVKInstaller installer = new(releases: new DXVKReleaseResolver(() => GplAsyncRelease));

        DXVKUpdateState state = await installer.CheckUpdateAsync(game, DXVKVariant.GplAsync);

        Assert.IsTrue(state.UpdateAvailable);
        Assert.AreEqual("upstream", state.InstalledVariant);
        StringAssert.Contains(state.Message, "switches the wrapper");
    }

    [TestMethod]
    public async Task CheckUpdateStillBlocksADowngradeWithinTheSameVariant()
    {
        string game = CreateGameDirectory();
        File.WriteAllText(DXVKInstaller.DllPath(game), "upstream");
        File.WriteAllText(DXVKInstaller.VersionPath(game), "9.9.0\n");
        DXVKInstaller installer = new(releases: new DXVKReleaseResolver(() => """{"tag_name":"v1.0.0","assets":[]}"""));

        DXVKUpdateState state = await installer.CheckUpdateAsync(game);

        Assert.IsFalse(state.UpdateAvailable);
        StringAssert.Contains(state.Message, "newest available");
    }

    private static string CreateGameDirectory()
    {
        string game = Path.Combine(Path.GetTempPath(), "laa-dxvk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "left4dead2.exe"), "image");
        return game;
    }

    /// <summary>Builds a zip archive holding the given members.</summary>
    private static MemoryStream BuildZip(params (string Name, string Content)[] members)
    {
        MemoryStream zip = new();
        using (System.IO.Compression.ZipArchive archive =
                   new(zip, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string content) in members)
            {
                using Stream body = archive.CreateEntry(name).Open();
                body.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        zip.Position = 0;
        return zip;
    }

    /// <summary>Builds a gzip-compressed tar stream holding the given members.</summary>
    private static MemoryStream BuildTar(params (string Name, string Content)[] members)
    {
        MemoryStream tar = BuildTarStream(members);
        MemoryStream gzip = new();
        using (System.IO.Compression.GZipStream compressor =
                   new(gzip, System.IO.Compression.CompressionMode.Compress, leaveOpen: true))
        {
            tar.CopyTo(compressor);
        }

        gzip.Position = 0;
        return gzip;
    }

    private static MemoryStream BuildTarStream(params (string Name, string Content)[] members)
    {
        MemoryStream tar = new();
        foreach ((string name, string content) in members)
        {
            byte[] payload = Encoding.UTF8.GetBytes(content);
            tar.Write(TarHeader(name, payload.Length));
            tar.Write(payload);
            tar.Write(new byte[(TarArchive.BlockSize - payload.Length % TarArchive.BlockSize) % TarArchive.BlockSize]);
        }

        tar.Write(new byte[TarArchive.BlockSize * 2]);
        tar.Position = 0;
        return tar;
    }

    private static byte[] TarHeader(string name, long size)
    {
        byte[] header = new byte[TarArchive.BlockSize];
        Encoding.ASCII.GetBytes(name).CopyTo(header, 0);
        WriteOctal(size, header, 124, 12);
        WriteOctal(0b110_101_101, header, 100, 8);
        WriteOctal(0, header, 108, 8);
        WriteOctal(0, header, 116, 8);
        header[156] = (byte)'0';
        Encoding.ASCII.GetBytes("ustar\0").CopyTo(header, 257);
        Encoding.ASCII.GetBytes("00").CopyTo(header, 263);
        return header;
    }

    private static void WriteOctal(long value, byte[] buffer, int offset, int width)
    {
        string text = Convert.ToString(value, 8).PadLeft(width - 1, '0');
        Encoding.ASCII.GetBytes(text + "\0").CopyTo(buffer, offset);
    }
}