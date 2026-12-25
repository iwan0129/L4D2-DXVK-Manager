using System.Net.Http;
using DXVKManager.Core.Game;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DXVKManager.Desktop.Tests;

[TestClass]
public class DXVKReleaseTests
{
    [TestMethod]
    public void ParseReadsTheTagAndBuildsTheArchiveUrl()
    {
        DXVKReleaseInfo? release = DXVKReleaseResolver.Parse("""{"tag_name":"v2.5.1","assets":[]}""");

        Assert.IsNotNull(release);
        Assert.AreEqual("2.5.1", release.Version);
        Assert.AreEqual("https://github.com/doitsujin/dxvk/releases/download/v2.5.1/dxvk-2.5.1.tar.gz", release.ArchiveUrl);
        Assert.AreEqual("latest release", release.Source);
    }

    [TestMethod]
    public void ParseReturnsNullWhenThePayloadHasNoUsableTag()
    {
        Assert.IsNull(DXVKReleaseResolver.Parse("""{"assets":[]}"""));
        Assert.IsNull(DXVKReleaseResolver.Parse("""{"tag_name":"nightly"}"""));
        Assert.IsNull(DXVKReleaseResolver.Parse("""{"tag_name":""}"""));
    }

    [TestMethod]
    public void TryLatestReturnsNullWhenTheRequestFails()
    {
        var resolver = new DXVKReleaseResolver(() => throw new HttpRequestException("offline"));

        Assert.IsNull(resolver.TryLatest());
    }

    [TestMethod]
    public void TryLatestReturnsNullWhenThePayloadIsNotJson()
    {
        var resolver = new DXVKReleaseResolver(() => "not json");

        Assert.IsNull(resolver.TryLatest());
    }

    [TestMethod]
    public void VersionFromTagStripsTheLeadingV()
    {
        Assert.AreEqual("2.5.1", DXVKReleaseResolver.VersionFromTag("v2.5.1"));
        Assert.AreEqual("2.5.1", DXVKReleaseResolver.VersionFromTag("V2.5.1"));
        Assert.AreEqual(string.Empty, DXVKReleaseResolver.VersionFromTag("beta"));
        Assert.AreEqual(string.Empty, DXVKReleaseResolver.VersionFromTag(null));
    }

    [TestMethod]
    public void IsNewerCompairsDottedVersions()
    {
        Assert.IsTrue(DXVKVersion.IsNewer("2.0", "1.10.2"));
        Assert.IsTrue(DXVKVersion.IsNewer("1.10.3", "1.10.2"));
        Assert.IsTrue(DXVKVersion.IsNewer("2", "1.9.9"));
        Assert.IsFalse(DXVKVersion.IsNewer("1.10.2", "1.10.2"));
        Assert.IsFalse(DXVKVersion.IsNewer("1.9", "1.10.2"));
        Assert.IsFalse(DXVKVersion.IsNewer("unknown", "1.0"));
    }
}