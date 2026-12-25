using System.IO;
using DxvkManager.Core.Pe;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Patcher = DxvkManager.Core.Pe.LaaPatcher;

namespace DxvkManager.Desktop.Tests;

[TestClass]
public class PePatchTests
{
    private const int PeHeader = 0x80;
    private const int OptionalHeader = PeHeader + 24;

    /// <summary>Builds a minimal image whose only relevant field is DllCharacteristics.</summary>
    private static byte[] BuildImage(ushort dllCharacteristics, ushort magic = 0x010B)
    {
        byte[] data = new byte[512];
        data[0] = (byte)'M';
        data[1] = (byte)'Z';
        WriteInt32(data, 0x3C, PeHeader);
        WriteInt32(data, PeHeader, 0x00004550);       // "PE\0\0"
        WriteInt16(data, PeHeader + 4, PeImage.MachineI386);
        WriteInt16(data, OptionalHeader, magic);
        WriteInt16(data, OptionalHeader + 70, dllCharacteristics);
        return data;
    }

    private static void WriteInt16(byte[] data, int offset, ushort value) =>
        BitConverter.TryWriteBytes(data.AsSpan(offset, 2), value);

    private static void WriteInt32(byte[] data, int offset, int value) =>
        BitConverter.TryWriteBytes(data.AsSpan(offset, 4), value);

    [TestMethod]
    public void ParseReadsDllCharacteristicsFromPe32()
    {
        PeImage image = PeImage.Parse(BuildImage(0x0002));
        Assert.IsTrue(image.Is32Bit);
        Assert.AreEqual((ushort)0x0002, image.DllCharacteristics);
        Assert.AreEqual(OptionalHeader + 70, image.DllCharacteristicsOffset);
        Assert.IsFalse(image.IsLargeAddressAware);
    }

    [TestMethod]
    public void ParseUsesThePe32PlusOffset()
    {
        PeImage image = PeImage.Parse(BuildImage(0x0000, 0x020B));
        Assert.IsFalse(image.Is32Bit);
        Assert.AreEqual(OptionalHeader + 68, image.DllCharacteristicsOffset);
    }

    [TestMethod]
    public void SetLargeAddressAwareSetsTheFlag()
    {
        PeImage image = PeImage.Parse(BuildImage(0x0002));
        Assert.IsTrue(image.TrySetLargeAddressAware(out byte[] patched));

        PeImage after = PeImage.Parse(patched);
        Assert.IsTrue(after.IsLargeAddressAware);
        Assert.AreEqual((ushort)0x0022, after.DllCharacteristics);
    }

    [TestMethod]
    public void SetLargeAddressAwareIsIdempotent()
    {
        PeImage image = PeImage.Parse(BuildImage(0x0002));
        Assert.IsTrue(image.TrySetLargeAddressAware(out byte[] patched));

        PeImage after = PeImage.Parse(patched);
        Assert.IsFalse(after.TrySetLargeAddressAware(out _));
    }

    [TestMethod]
    public void ParseRejectsANonPeFile()
    {
        Assert.Throws<InvalidDataException>(() => PeImage.Parse(new byte[512]));
    }

    [TestMethod]
    public void ApplyBacksUpVerifiesAndRestores()
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".exe");
        try
        {
            File.WriteAllBytes(path, BuildImage(0x0002));

            PatchOutcome outcome = Patcher.Apply(path);
            Assert.IsTrue(outcome.Changed);
            Assert.IsTrue(File.Exists(path + Patcher.BackupSuffix));
            Assert.IsTrue(PeImage.Parse(File.ReadAllBytes(path)).IsLargeAddressAware);

            PatchOutcome second = Patcher.Apply(path);
            Assert.IsFalse(second.Changed);
            Assert.AreEqual("Already patched.", second.Message);

            PatchOutcome restored = Patcher.Restore(path);
            Assert.IsTrue(restored.Changed);
            Assert.IsFalse(PeImage.Parse(File.ReadAllBytes(path)).IsLargeAddressAware);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + Patcher.BackupSuffix);
        }
    }

    [TestMethod]
    public void ApplyRejectsMissingFile()
    {
        PatchOutcome outcome = Patcher.Apply(Path.Combine(Path.GetTempPath(), "no-such-file.exe"));
        Assert.IsFalse(outcome.Changed);
        Assert.AreEqual("File not found.", outcome.Message);
    }
}