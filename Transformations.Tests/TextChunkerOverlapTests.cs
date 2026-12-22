using NUnit.Framework;
using Transformations.Text;

namespace Transformations.Tests;

[TestFixture]
public sealed class TextChunkerOverlapTests
{
    private static IReadOnlyList<TextChunk> Chunk(string text, string method, int budget) => method switch
    {
        "sentences" => TextChunker.ChunkBySentences(text, budget, overlap: 2),
        "sentence-segment" => TextChunker.ChunkBySentences(text, budget, overlapMode: OverlapMode.Segment),
        "paragraphs" => TextChunker.ChunkByParagraphs(text, budget, overlap: 2),
        "paragraph-segment" => TextChunker.ChunkByParagraphs(text, budget, overlapMode: OverlapMode.Segment),
        "tokens" => TextChunker.ChunkByTokens(text, budget, segment => segment.Length, overlapTokens: 2),
        _ => throw new ArgumentOutOfRangeException(nameof(method))
    };

    [TestCase("sentences")]
    [TestCase("sentence-segment")]
    [TestCase("paragraphs")]
    [TestCase("paragraph-segment")]
    [TestCase("tokens")]
    public void Overlap_DoesNotEmitTrailingDuplicate(string method)
    {
        const string text = "First.\n\nSecond.";
        var chunks = Chunk(text, method, 100);
        Assert.That(chunks, Has.Count.EqualTo(1));
        Assert.That(chunks[0].Text, Is.EqualTo(text));
    }

    [TestCase("sentences")]
    [TestCase("sentence-segment")]
    [TestCase("paragraphs")]
    [TestCase("paragraph-segment")]
    [TestCase("tokens")]
    public void Overlap_DoesNotEmitChunkWithNoNewText(string method)
    {
        const string text = "One.\n\nTwo.\n\nA longer segment.";
        var chunks = Chunk(text, method, 10);
        Assert.That(chunks.Select(c => c.Text), Is.EqualTo(new[] { "One.\n\nTwo.", "A longer segment." }));
        Assert.That(chunks.All(c => c.Text == text[c.StartOffset..c.EndOffset]), Is.True);
    }

    [TestCase("sentences")]
    [TestCase("sentence-segment")]
    [TestCase("paragraphs")]
    [TestCase("paragraph-segment")]
    [TestCase("tokens")]
    public void Overlap_StillRepeatsPreviousSegmentWhenNewTextFits(string method)
    {
        const string text = "One.\n\nTwo.\n\nThree.";
        var chunks = Chunk(text, method, 12);
        Assert.That(chunks.Select(c => c.Text), Is.EqualTo(new[] { "One.\n\nTwo.", "Two.\n\nThree." }));
    }
}
