using System.IO;
using System.Text;

namespace DxvkManager.Core.Archive;

/// <summary>
/// Minimal reader for the tar stream inside a DXVK release archive. Only the member the
/// installer needs is ever written to disk; everything else is skipped over.
/// </summary>
public static class TarArchive
{
    public const int BlockSize = 512;

    /// <summary>
    /// Matches a member against the requested path, allowing the release folder prefix that
    /// <c>dxvk-&lt;version&gt;.tar.gz</c> puts in front of every entry.
    /// </summary>
    private static bool Matches(string name, string wanted) =>
        name == wanted || name.EndsWith("/" + wanted, StringComparison.Ordinal);

    /// <summary>
    /// Reads <paramref name="tarStream"/> and writes the member called
    /// <paramref name="memberName"/> into <paramref name="destinationDirectory"/>.
    /// Returns the written path, or null when the member is not present.
    /// </summary>
    public static string? ExtractMember(Stream tarStream, string memberName, string destinationDirectory)
    {
        string wanted = Normalize(memberName);
        byte[] header = new byte[BlockSize];
        string? longName = null;

        while (ReadBlock(tarStream, header) == BlockSize)
        {
            if (header[0] == 0)
            {
                // An empty header block terminates the archive.
                break;
            }

            string name = ReadString(header.AsSpan(), 0, 100);
            if (longName is not null)
            {
                name = longName;
                longName = null;
            }

            string prefix = ReadString(header.AsSpan(), 157, 156);
            if (prefix.Length > 0)
            {
                name = prefix + "/" + name;
            }

            long size = ReadSize(header.AsSpan(), 124, 12);
            char typeFlag = (char)header[156];

            if (typeFlag == 'L')
            {
                longName = ReadBlock(tarStream, header) == BlockSize
                    ? ReadString(header.AsSpan(), 0, BlockSize).TrimEnd('\0')
                    : string.Empty;
                continue;
            }

            if ((typeFlag == '0' || typeFlag == '\0') && Matches(Normalize(name), wanted))
            {
                Directory.CreateDirectory(destinationDirectory);
                string target = Path.Combine(destinationDirectory, Path.GetFileName(name));
                using (FileStream output = File.Create(target))
                {
                    CopyExactly(tarStream, output, size);
                }

                // The data area is padded to a whole number of blocks.
                Skip(tarStream, (BlockSize - size % BlockSize) % BlockSize);
                return target;
            }

            Skip(tarStream, ((size + BlockSize - 1) / BlockSize) * BlockSize);
        }

        return null;
    }

    private static string Normalize(string path) =>
        path.Replace('\\', '/').Trim('/').ToLowerInvariant();

    private static string ReadString(ReadOnlySpan<byte> buffer, int offset, int length)
    {
        int end = offset;
        int limit = offset + length;
        while (end < limit && buffer[end] != 0)
        {
            end++;
        }

        return Encoding.ASCII.GetString(buffer.Slice(offset, end - offset));
    }

    private static long ReadSize(ReadOnlySpan<byte> buffer, int offset, int length)
    {
        if ((buffer[offset] & 0x80) != 0)
        {
            // GNU base-256 encoding, used for sizes that do not fit the octal field.
            long value = 0;
            for (int i = 1; i < length; i++)
            {
                value = (value << 8) | buffer[offset + i];
            }

            return value;
        }

        // The size field holds base-8 digits, NUL or space padded.
        long octal = 0;
        for (int i = 0; i < length; i++)
        {
            char digit = (char)buffer[offset + i];
            if (digit == 0 || digit == ' ')
            {
                break;
            }

            octal = (octal << 3) | (long)(digit - '0');
        }

        return octal;
    }

    private static int ReadBlock(Stream stream, byte[] buffer)
    {
        int read = 0;
        while (read < BlockSize)
        {
            int got = stream.Read(buffer, read, BlockSize - read);
            if (got <= 0)
            {
                break;
            }

            read += got;
        }

        return read;
    }

    private static void CopyExactly(Stream source, Stream destination, long count)
    {
        byte[] buffer = new byte[16 * 1024];
        long remaining = count;
        while (remaining > 0)
        {
            int read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (read <= 0)
            {
                throw new EndOfStreamException("The archive ended before the member was complete.");
            }

            destination.Write(buffer, 0, read);
            remaining -= read;
        }
    }

    private static void Skip(Stream stream, long count)
    {
        byte[] buffer = new byte[16 * 1024];
        long remaining = count;
        while (remaining > 0)
        {
            int read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (read <= 0)
            {
                return;
            }

            remaining -= read;
        }
    }
}
