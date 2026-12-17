using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Transformations.Text;

namespace Transformations.Tests;

[TestFixture]
public class ZipAndChunkBoundaryTests
{
    private static byte[] Archive(int count)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (int i = 0; i < count; i++)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"part{i}.txt").Open());
                writer.Write($"part {i}");
            }
        }
        return stream.ToArray();
    }

    [TestCase("archive.zip")]
    [TestCase("book.epub")]
    [TestCase("document.odt")]
    [TestCase("disguised.txt")]
    public void Facade_RejectsPhysicalEntryCountBeforeRouting(string name)
    {
        var result = new TextExtractor().GetText(name, Archive(3), new ExtractionOptions { MaxContainerEntries = 2 });
        Assert.That(result.ErrorKind, Is.EqualTo(ExtractionErrorKind.LimitExceeded));
    }

    [Test]
    public void DirectExtractors_RejectAllPhysicalEntriesIncludingNonSpineItems()
    {
        var data = Archive(3);
        var options = new ExtractionOptions { MaxContainerEntries = 2 };
        Assert.Throws<ExtractionLimitExceededException>(() => new ZipExtractor(Array.Empty<ITextExtractor>()).ExtractText(data, options));
        Assert.Throws<ExtractionLimitExceededException>(() => new EpubExtractor().ExtractText(data, options));
        Assert.Throws<ExtractionLimitExceededException>(() => new OdtExtractor().ExtractText(data, options));
    }

    [Test]
    public void OfficeParser_RejectsZipWithPreambleBeforeOpening()
    {
        var data = new byte[] { 1, 2, 3, 4 }.Concat(Archive(3)).ToArray();
        Assert.Throws<ExtractionLimitExceededException>(() => new ExcelExtractor().ExtractText(data,
            new ExtractionOptions { MaxContainerEntries = 2 }));
    }
    [Test]
    public void ForgedLowCount_CannotBypassPhysicalDirectoryLimit()
    {
        var data = Archive(3);
        int end = data.Length - 22;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(end + 8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(end + 10), 1);
        var result = new TextExtractor().GetText("disguised.txt", data, new ExtractionOptions { MaxContainerEntries = 2 });
        Assert.That(result.ErrorKind, Is.EqualTo(ExtractionErrorKind.LimitExceeded));
    }

    [Test]
    public void Detection_RejectsDeclaredExcessBeforeOpeningCorruptDirectory()
    {
        var data = Archive(1);
        int end = data.Length - 22;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(end + 8), 10001);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(end + 10), 10001);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(end + 16), uint.MaxValue - 1);
        Assert.Throws<ExtractionLimitExceededException>(() => TextExtractor.DetectFormat(data));
    }

    [Test]
    public void MalformedDirectory_IsReportedAsCorrupted()
    {
        var data = Archive(1);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(data.Length - 22 + 16), uint.MaxValue - 1);
        Assert.That(new TextExtractor().GetText("a.zip", data).ErrorKind, Is.EqualTo(ExtractionErrorKind.Corrupted));
    }

    [Test]
    public void Zip64Directory_IsValidatedAndLimited()
    {
        var data = Zip64(Archive(3));
        Assert.That(TextExtractor.DetectFormat(data), Is.EqualTo(".zip"));
        Assert.That(new TextExtractor().GetText("a.zip", data, new ExtractionOptions { MaxContainerEntries = 2 }).ErrorKind,
            Is.EqualTo(ExtractionErrorKind.LimitExceeded));
    }

    private static byte[] Zip64(byte[] data)
    {
        int end = data.Length - 22;
        var result = new byte[data.Length + 76];
        data.AsSpan(0, end).CopyTo(result);
        var record = result.AsSpan(end, 56);
        BinaryPrimitives.WriteUInt32LittleEndian(record, 0x06064b50);
        BinaryPrimitives.WriteUInt64LittleEndian(record[4..], 44);
        BinaryPrimitives.WriteUInt16LittleEndian(record[12..], 45);
        BinaryPrimitives.WriteUInt16LittleEndian(record[14..], 45);
        ulong count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(end + 10));
        BinaryPrimitives.WriteUInt64LittleEndian(record[24..], count);
        BinaryPrimitives.WriteUInt64LittleEndian(record[32..], count);
        BinaryPrimitives.WriteUInt64LittleEndian(record[40..], BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(end + 12)));
        BinaryPrimitives.WriteUInt64LittleEndian(record[48..], BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(end + 16)));
        var locator = result.AsSpan(end + 56, 20);
        BinaryPrimitives.WriteUInt32LittleEndian(locator, 0x07064b50);
        BinaryPrimitives.WriteUInt64LittleEndian(locator[8..], (ulong)end);
        BinaryPrimitives.WriteUInt32LittleEndian(locator[16..], 1);
        data.AsSpan(end).CopyTo(result.AsSpan(end + 76));
        var classic = result.AsSpan(end + 76);
        BinaryPrimitives.WriteUInt16LittleEndian(classic[8..], ushort.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(classic[10..], ushort.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(classic[12..], uint.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(classic[16..], uint.MaxValue);
        return result;
    }

    [TestCase(10, 3)]
    [TestCase(10, 9)]
    [TestCase(6, 2)]
    [TestCase(10, 0)]
    public void CharacterChunks_KeepWordBoundariesAndCoverSource(int max, int overlap)
    {
        const string text = "one two three four five six seven";
        var chunks = TextChunker.ChunkByCharacters(text, max, overlap);
        int covered = 0, previous = -1;
        foreach (var chunk in chunks)
        {
            Assert.That(chunk.StartOffset, Is.GreaterThan(previous));
            Assert.That(chunk.StartOffset, Is.LessThanOrEqualTo(covered));
            Assert.That(chunk.Text, Is.EqualTo(text[chunk.StartOffset..chunk.EndOffset]));
            if (chunk.StartOffset > 0)
                Assert.That(char.IsWhiteSpace(text[chunk.StartOffset - 1]) || char.IsWhiteSpace(text[chunk.StartOffset]), Is.True);
            if (chunk.EndOffset < text.Length)
                Assert.That(char.IsWhiteSpace(text[chunk.EndOffset - 1]) || char.IsWhiteSpace(text[chunk.EndOffset]), Is.True);
            previous = chunk.StartOffset;
            covered = Math.Max(covered, chunk.EndOffset);
        }
        Assert.That(covered, Is.EqualTo(text.Length));
    }

    [TestCase(DateHelper.TimeInterval.Hour, 3_600_000L)]
    [TestCase(DateHelper.TimeInterval.Minute, 60_000L)]
    [TestCase(DateHelper.TimeInterval.Second, 1_000L)]
    [TestCase(DateHelper.TimeInterval.Millisecond, 1L)]
    public void Milliseconds_UseCheckedIntAndWideLong(DateHelper.TimeInterval interval, long factor)
    {
        int max = (int)(int.MaxValue / factor);
        Assert.That(DateHelper.GetMilliseconds(interval, max), Is.EqualTo(max * factor));
        Assert.That(DateHelper.GetMillisecondsLong(interval, int.MaxValue), Is.EqualTo(int.MaxValue * factor));
        Assert.That(DateHelper.GetMillisecondsLong(interval, int.MinValue), Is.EqualTo(int.MinValue * factor));
        if (factor > 1)
        {
            Assert.Throws<OverflowException>(() => DateHelper.GetMilliseconds(interval, max + 1));
            Assert.Throws<OverflowException>(() => DateHelper.GetMilliseconds(interval, -max - 1));
        }
    }

    [Test]
    public void SectionOffsets_ReferToSyntheticSectionBodies()
    {
        var sections = new[] { new MarkdownSection(1, "First", "first", "Body"), new MarkdownSection(2, "Second", "second", "") };
        var chunks = TextChunker.ChunkBySections(sections);
        const string synthetic = "Body\nSecond";
        foreach (var chunk in chunks)
            Assert.That(synthetic[chunk.StartOffset..chunk.EndOffset], Is.EqualTo(chunk.Text));
    }
}