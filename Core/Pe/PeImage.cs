using System.IO;

namespace DXVKManager.Core.Pe;

/// <summary>
/// Reads the PE fields the LargeAddressAware patch touches and applies the flag in place.
/// The offsets are derived from the headers rather than hardcoded, so a rebuilt image
/// with a different optional-header size still patches correctly.
/// </summary>
public sealed class PeImage
{
    /// <summary>IMAGE_DLLCHARACTERISTICS_LARGE_ADDRESS_AWARE.</summary>
    public const ushort LargeAddressAwareFlag = 0x0020;

    /// <summary>IMAGE_FILE_MACHINE_I386.</summary>
    public const ushort MachineI386 = 0x014C;

    private const uint PeSignature = 0x00004550; // "PE\0\0"
    private const int OffsetE_lfanew = 0x3C;
    private const int OptionalHeaderMagicPe32 = 0x10B;
    private const int OptionalHeaderMagicPe32Plus = 0x20B;

    // DllCharacteristics sits after Characteristics, which is the last field before the
    // optional-header data directories; its offset depends on the optional-header size.
    private const int DllCharacteristicsOffsetPe32 = 70;
    private const int DllCharacteristicsOffsetPe32Plus = 68;

    private readonly byte[] data;

    private PeImage(byte[] data, int peHeaderOffset, int dllCharacteristicsOffset, ushort machine, ushort magic)
    {
        this.data = data;
        PeHeaderOffset = peHeaderOffset;
        DllCharacteristicsOffset = dllCharacteristicsOffset;
        Machine = machine;
        OptionalHeaderMagic = magic;
    }

    public int PeHeaderOffset { get; }

    public int DllCharacteristicsOffset { get; }

    public ushort Machine { get; }

    public ushort OptionalHeaderMagic { get; }

    public bool Is32Bit => OptionalHeaderMagic == OptionalHeaderMagicPe32;

    public ushort DllCharacteristics => ReadUInt16(data, DllCharacteristicsOffset);

    public bool IsLargeAddressAware => (DllCharacteristics & LargeAddressAwareFlag) != 0;

    /// <summary>Parses a loaded PE image, or throws when the bytes are not a supported image.</summary>
    public static PeImage Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Length < OffsetE_lfanew + 4)
        {
            throw new InvalidDataException("The file is too small to contain a PE header.");
        }

        if (data[0] != (byte)'M' || data[1] != (byte)'Z')
        {
            throw new InvalidDataException("The file does not start with the DOS 'MZ' signature.");
        }

        int peHeaderOffset = BitConverter.ToInt32(data, OffsetE_lfanew);
        if (peHeaderOffset <= 0 || peHeaderOffset + 24 > data.Length)
        {
            throw new InvalidDataException("The PE header offset points outside the file.");
        }

        if (BitConverter.ToUInt32(data, peHeaderOffset) != PeSignature)
        {
            throw new InvalidDataException("The PE signature is missing at the recorded header offset.");
        }

        ushort magic = ReadUInt16(data, peHeaderOffset + 24);
        int dllOffset = magic switch
        {
            OptionalHeaderMagicPe32 => peHeaderOffset + 24 + DllCharacteristicsOffsetPe32,
            OptionalHeaderMagicPe32Plus => peHeaderOffset + 24 + DllCharacteristicsOffsetPe32Plus,
            _ => -1,
        };

        if (dllOffset < 0 || dllOffset + 2 > data.Length)
        {
            throw new InvalidDataException("The optional header does not contain a DllCharacteristics field.");
        }

        return new PeImage(data, peHeaderOffset, dllOffset, ReadUInt16(data, peHeaderOffset + 4), magic);
    }

    /// <summary>Sets the LargeAddressAware bit and returns the bytes to write. Returns false when already set.</summary>
    public bool TrySetLargeAddressAware(out byte[] patched)
    {
        if (IsLargeAddressAware)
        {
            patched = Array.Empty<byte>();
            return false;
        }

        byte[] copy = (byte[])data.Clone();
        WriteUInt16(copy, DllCharacteristicsOffset, (ushort)(DllCharacteristics | LargeAddressAwareFlag));
        patched = copy;
        return true;
    }

    private static ushort ReadUInt16(byte[] buffer, int offset) => BitConverter.ToUInt16(buffer, offset);

    private static void WriteUInt16(byte[] buffer, int offset, ushort value) =>
        BitConverter.TryWriteBytes(buffer.AsSpan(offset, 2), value);
}