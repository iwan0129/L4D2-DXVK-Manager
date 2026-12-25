using System.IO;
using LAAPatcher.Core.Game;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LAAPatcher.Desktop.Tests;

[TestClass]
public class GameTreeMirrorTests
{
    [TestMethod]
    public void Build_ReportsProgressForEachMirroredFile()
    {
        string source = CreateTree(("a.dll", "a"), ("sub/b.dll", "b"));
        string destination = Path.Combine(Path.GetTempPath(), "laa-mirror-" + Guid.NewGuid().ToString("N"));
        List<PatchProgress> reports = [];

        try
        {
            GameTreeMirror.Build(source, destination, [".laapatched"], new Progress<PatchProgress>(p =>
            {
                lock (reports)
                {
                    reports.Add(p);
                }
            }));

            PatchProgress[] snapshot;
            lock (reports)
            {
                snapshot = reports.ToArray();
            }

            Assert.AreEqual(2, snapshot[^1].Completed);
            Assert.AreEqual(2, snapshot[^1].Total);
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
    public void Build_SkipsTheStagingFolder()
    {
        string source = CreateTree(("a.dll", "a"), (".laapatched/stale.dll", "stale"));
        string destination = Path.Combine(Path.GetTempPath(), "laa-mirror-" + Guid.NewGuid().ToString("N"));

        try
        {
            GameTreeMirror.Build(source, destination, [".laapatched"]);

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