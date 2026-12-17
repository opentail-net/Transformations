using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Transformations.Audio.IO;

namespace Transformations.Audio.Tests.IO;

[TestFixture]
public class WaveRiffBoundaryTests
{
    [Test]
    public void Read_IgnoresAppendedDataOutsideRiff()
    {
        var original = WavePcm16Writer.ToWaveBytes([123, -456], sampleRate: 8000, channels: 1);
        var bytes = original.Concat(new byte[] { 100, 97, 116, 97, 2, 0, 0, 0, 0xff, 0x7f }).ToArray();
        using var stream = new MemoryStream(bytes);
        var result = WavePcm16Reader.Read(stream);
        Assert.That(result.Samples, Is.EqualTo(new short[] { 123, -456 }));
        Assert.That(stream.Position, Is.EqualTo(original.Length));
    }

    [Test]
    public void Read_RejectsChunkThatCrossesRiffBoundaryEvenWithTrailingBytes()
    {
        var original = WavePcm16Writer.ToWaveBytes([123], sampleRate: 8000, channels: 1);
        var bytes = original.Concat(new byte[4]).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40), 6);
        var error = Assert.Throws<InvalidDataException>(() => WavePcm16Reader.Read(bytes));
        Assert.That(error!.Message, Does.Contain("RIFF boundary"));
    }

    [Test]
    public void Read_RejectsIncompleteChunkHeaderAtRiffEnd()
    {
        var bytes = WavePcm16Writer.ToWaveBytes([123], sampleRate: 8000, channels: 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)(bytes.Length - 8 + 1));
        Assert.Throws<InvalidDataException>(() => WavePcm16Reader.Read(bytes));
    }
}