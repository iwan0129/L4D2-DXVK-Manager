using System.Net.Http;
using LAAPatcher.Core.Game;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LAAPatcher.Desktop.Tests;

[TestClass]
public class DxvkReleaseTests
{
    [TestMethod]
    public void Parse_ReadsTheTagAndBuildsTheArchiveUrl()
    {
        DxvkReleaseInfo? release = DxvkReleaseResolver.Parse("""{"tag_name":"v2.5.1","assets":[]}""");

        Assert.IsNotNull(release);
        Assert.AreEqual("2.5.1", release.Version);
        Assert.AreEqual("https://github.com/doitsujin/dxvk/releases/download/v2.5.1/dxvk-2.5.1.tar.gz", release.ArchiveUrl);
        Assert.AreEqual("latest release", release.Source);
    }

    [TestMethod]
    public void Parse_ReturnsNull_WhenThePayloadHasNoUsableTag()
    {
        Assert.IsNull(DxvkReleaseResolver.Parse("""{"assets":[]}"""));
        Assert.IsNull(DxvkReleaseResolver.Parse("""{"tag_name":"nightly"}"""));
        Assert.IsNull(DxvkReleaseResolver.Parse("""{"tag_name":""}"""));
    }

    [TestMethod]
    public void TryLatest_ReturnsNull_WhenTheRequestFails()
    {
        var resolver = new DxvkReleaseResolver(() => throw new HttpRequestException("offline"));

        Assert.IsNull(resolver.TryLatest());
    }

    [TestMethod]
    public void TryLatest_ReturnsNull_WhenThePayloadIsNotJson()
    {
        var resolver = new DxvkReleaseResolver(() => "not json");

        Assert.IsNull(resolver.TryLatest());
    }

    [TestMethod]
    public void VersionFromTag_StripsTheLeadingV()
    {
        Assert.AreEqual("2.5.1", DxvkReleaseResolver.VersionFromTag("v2.5.1"));
        Assert.AreEqual("2.5.1", DxvkReleaseResolver.VersionFromTag("V2.5.1"));
        Assert.AreEqual(string.Empty, DxvkReleaseResolver.VersionFromTag("beta"));
        Assert.AreEqual(string.Empty, DxvkReleaseResolver.VersionFromTag(null));
    }

    [TestMethod]
    public void IsNewer_CompairsDottedVersions()
    {
        Assert.IsTrue(DxvkVersion.IsNewer("2.0", "1.10.2"));
        Assert.IsTrue(DxvkVersion.IsNewer("1.10.3", "1.10.2"));
        Assert.IsTrue(DxvkVersion.IsNewer("2", "1.9.9"));
        Assert.IsFalse(DxvkVersion.IsNewer("1.10.2", "1.10.2"));
        Assert.IsFalse(DxvkVersion.IsNewer("1.9", "1.10.2"));
        Assert.IsFalse(DxvkVersion.IsNewer("unknown", "1.0"));
    }
}