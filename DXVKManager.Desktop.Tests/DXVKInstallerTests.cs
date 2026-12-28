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
    public async Task TryLatestAsyncReturnsNullWhenTheRequestFails()
    {
        var resolver = new DXVKReleaseResolver(() => throw new HttpRequestException("offline"));

        Assert.IsNull(await resolver.TryLatestAsync());
    }

    [TestMethod]
    public async Task TryLatestAsyncReturnsNullWhenThePayloadIsNotJson()
    {
        var resolver = new DXVKReleaseResolver(() => "not json");

        Assert.IsNull(await resolver.TryLatestAsync());
    }

    [TestMethod]
    public async Task TryLatestAsyncReadsTheReleaseFromTheInjectedPayload()
    {
        var resolver = new DXVKReleaseResolver(() => """{"tag_name":"v2.5.1","assets":[]}""");

        DXVKReleaseInfo? release = await resolver.TryLatestAsync();

        Assert.IsNotNull(release);
        Assert.AreEqual("2.5.1", release.Version);
        Assert.AreEqual("latest release", release.Source);
    }

    [TestMethod]
    public async Task TryLatestAsyncHonoursCancellation()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        bool observed = false;
        var resolver = new DXVKReleaseResolver(
            jsonFactoryAsync: token =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult("""{"tag_name":"v2.5.1","assets":[]}""");
            });

        try
        {
            await resolver.TryLatestAsync(cancellationToken: cancelled.Token);
        }
        catch (OperationCanceledException)
        {
            observed = true;
        }

        Assert.IsTrue(observed, "a cancelled token should surface as OperationCanceledException");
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