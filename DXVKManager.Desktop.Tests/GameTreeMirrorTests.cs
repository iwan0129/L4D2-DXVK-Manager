using System.IO;
using DXVKManager.Core.Game;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DXVKManager.Desktop.Tests;

[TestClass]
public class GameTreeMirrorTests
{
    [TestMethod]
    public async Task BuildAsyncReportsProgressForEachMirroredFile()
    {
        string source = CreateTree(("a.dll", "a"), ("sub/b.dll", "b"));
        string destination = Path.Combine(Path.GetTempPath(), "laa-mirror-" + Guid.NewGuid().ToString("N"));
        List<PatchProgress> reports = [];

        try
        {
            await GameTreeMirror.BuildAsync(source, destination, [".laapatched"], new CollectingProgress(reports));

            PatchProgress snapshot = reports[^1];
            Assert.AreEqual(3, reports.Count, "one report before the mirror plus one per mirrored file");
            Assert.AreEqual(2, snapshot.Completed);
            Assert.AreEqual(2, snapshot.Total);
            Assert.IsTrue(File.Exists(Path.Combine(destination, "a.dll")));
            Assert.IsTrue(File.Exists(Path.Combine(destination, "sub", "b.dll")));
        }
        finally
        {
            Directory.Delete(source, recursive: true);
            if (Directory.Exists(destination))
            {
                Directory.Delete(destination, recursive: true);
            }
        }
    }

    [TestMethod]
    public async Task BuildAsyncSkipsTheStagingFolder()
    {
        string source = CreateTree(("a.dll", "a"), (".laapatched/stale.dll", "stale"));
        string destination = Path.Combine(Path.GetTempPath(), "laa-mirror-" + Guid.NewGuid().ToString("N"));

        try
        {
            await GameTreeMirror.BuildAsync(source, destination, [".laapatched"]);

            Assert.IsTrue(File.Exists(Path.Combine(destination, "a.dll")));
            Assert.IsFalse(Directory.Exists(Path.Combine(destination, ".laapatched")));
        }
        finally
        {
            Directory.Delete(source, recursive: true);
            if (Directory.Exists(destination))
            {
                Directory.Delete(destination, recursive: true);
            }
        }
    }

    [TestMethod]
    public async Task BuildAsyncStopsOnCancellation()
    {
        string source = CreateTree(("a.dll", "a"), ("sub/b.dll", "b"));
        string destination = Path.Combine(Path.GetTempPath(), "laa-mirror-" + Guid.NewGuid().ToString("N"));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        try
        {
            try
            {
                await GameTreeMirror.BuildAsync(source, destination, [".laapatched"], cancellationToken: cancelled.Token);
                Assert.Fail("a cancelled token should abort the mirror");
            }
            catch (OperationCanceledException)
            {
                // expected
            }
        }
        finally
        {
            Directory.Delete(source, recursive: true);
            DeleteIfPresent(destination);
        }
    }

    private static void DeleteIfPresent(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static string CreateTree(params (string Relative, string Content)[] files)
    {
        string root = Path.Combine(Path.GetTempPath(), "laa-src-" + Guid.NewGuid().ToString("N"));
        foreach ((string relative, string content) in files)
        {
            string path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        return root;
    }
}