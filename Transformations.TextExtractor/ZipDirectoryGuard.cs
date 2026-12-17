using System.Buffers.Binary;
using System.IO.Compression;

namespace Transformations.Text;

/// <summary>Validates ZIP directory records without allocating archive entries.</summary>
internal static class ZipDirectoryGuard
{
    private const uint EndSignature = 0x06054b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const uint EntrySignature = 0x02014b50;

    internal static ZipArchive Open(byte[] data, ExtractionOptions? options, string format)
    {
        int limit = options?.MaxContainerEntries ?? ExtractionGuard.DefaultMaxContainerEntries;
        Validate(data, limit, format);
        var stream = new MemoryStream(data, writable: false);
        ZipArchive? archive = null;
        try
        {
            archive = new ZipArchive(stream, ZipArchiveMode.Read);
            if (archive.Entries.Count > limit)
                throw new ExtractionLimitExceededException($"{format} has {archive.Entries.Count} entries; the limit is {limit}.");
            return archive;
        }
        catch
        {
            if (archive != null) archive.Dispose();
            else stream.Dispose();
            throw;
        }
    }

    // ZIP readers can find an archive after a preamble. Check the end record
    // as well as the leading signature before delegating to another parser.
    internal static bool HasEndRecord(ReadOnlySpan<byte> data)
    {
        int min = Math.Max(0, data.Length - 22 - ushort.MaxValue);
        for (int i = data.Length - 22; i >= min; i--)
            if (BinaryPrimitives.ReadUInt32LittleEndian(data[i..]) == EndSignature) return true;
        return false;
    }
    internal static void Validate(ReadOnlySpan<byte> data, int limit, string format)
    {
        if (limit < 0) throw new ArgumentOutOfRangeException(nameof(limit));
        static ushort U16(ReadOnlySpan<byte> s, int i) => BinaryPrimitives.ReadUInt16LittleEndian(s[i..]);
        static uint U32(ReadOnlySpan<byte> s, int i) => BinaryPrimitives.ReadUInt32LittleEndian(s[i..]);
        static ulong U64(ReadOnlySpan<byte> s, int i) => BinaryPrimitives.ReadUInt64LittleEndian(s[i..]);
        static InvalidDataException Invalid() => new("Invalid or unsupported ZIP central directory.");

        int end = -1;
        for (int i = data.Length - 22, min = Math.Max(0, data.Length - 22 - ushort.MaxValue); i >= min; i--)
        {
            if (U32(data, i) != EndSignature) continue;
            // The ZIP reader searches backwards for the last end record. Reject an
            // ambiguous signature in a comment rather than validate a different record.
            if (U16(data, i + 20) != data.Length - i - 22) throw Invalid();
            end = i;
            break;
        }
        if (end < 0 || U16(data, end + 4) != 0 || U16(data, end + 6) != 0) throw Invalid();

        ulong count = U16(data, end + 10);
        ulong size = U32(data, end + 12);
        ulong offset = U32(data, end + 16);
        int directoryEnd = end;
        if (count == ushort.MaxValue || size == uint.MaxValue || offset == uint.MaxValue)
        {
            int locator = end - 20;
            if (locator < 0 || U32(data, locator) != Zip64LocatorSignature ||
                U32(data, locator + 4) != 0 || U32(data, locator + 16) != 1) throw Invalid();
            ulong recordOffset = U64(data, locator + 8);
            if (recordOffset > (ulong)locator || (ulong)locator - recordOffset < 56) throw Invalid();
            int record = (int)recordOffset;
            if (U32(data, record) != Zip64EndSignature || U64(data, record + 4) != (ulong)(locator - record - 12) ||
                U32(data, record + 16) != 0 || U32(data, record + 20) != 0 ||
                U64(data, record + 24) != U64(data, record + 32)) throw Invalid();
            count = U64(data, record + 32);
            size = U64(data, record + 40);
            offset = U64(data, record + 48);
            directoryEnd = record;
        }
        else if (U16(data, end + 8) != count) throw Invalid();

        if (count > (ulong)limit)
            throw new ExtractionLimitExceededException($"{format} declares {count} entries; the limit is {limit}.");
        if (offset > (ulong)directoryEnd || size != (ulong)directoryEnd - offset) throw Invalid();

        int pos = (int)offset;
        int actual = 0;
        while (pos < directoryEnd)
        {
            if (directoryEnd - pos < 46 || U32(data, pos) != EntrySignature) throw Invalid();
            int length = 46 + U16(data, pos + 28) + U16(data, pos + 30) + U16(data, pos + 32);
            if (length > directoryEnd - pos) throw Invalid();
            if (++actual > limit)
                throw new ExtractionLimitExceededException($"{format} has more than {limit} entries.");
            pos += length;
        }
        if ((ulong)actual != count) throw Invalid();
    }
}