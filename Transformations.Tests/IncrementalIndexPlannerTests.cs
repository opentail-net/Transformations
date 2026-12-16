using NUnit.Framework;
using Transformations.Diff.Indexing;

namespace Transformations.Tests;

[TestFixture]
public sealed class IncrementalIndexPlannerTests
{
    private static IndexChunk C(string id, string text, string? metadata = null) => IndexChunk.Create(id, text, metadata);
    private static IndexSnapshot S(string revision, params IndexChunk[] chunks) => new("doc", revision, "v1", true, chunks);

    [Test]
    public void PlansOnlyNecessaryWorkAndKeepsPositions()
    {
        var before = S("r1", C("a", "A"), C("b", "B"), C("c", "C"), C("d", "D"), C("e", "E"));
        var after = S("r2", C("a", "A"), C("c", "changed"), C("b", "B"), C("e", "E", "new"), C("f", "F"));
        var plan = IncrementalIndexPlanner.Plan(before, after);
        Assert.That(plan.CanApply, Is.True);
        Assert.That(plan.ExpectedRevision, Is.EqualTo("r1"));
        Assert.That(plan.Actions.Select(a => (a.Chunk.Id, a.Kind)), Is.EqualTo(new[]
        {
            ("a", IndexActionKind.Retain), ("c", IndexActionKind.Reembed),
            ("b", IndexActionKind.UpdateMetadata), ("e", IndexActionKind.UpdateMetadata),
            ("f", IndexActionKind.Add), ("d", IndexActionKind.Delete)
        }));
        Assert.That(plan.Actions.Last().OldIndex, Is.EqualTo(3));
    }

    [Test]
    public void PipelineChangesRequireNewEmbeddings()
    {
        var before = S("r1", C("a", "A"));
        var after = before with { PipelineVersion = "v2" };
        Assert.That(IncrementalIndexPlanner.Plan(before, after).Actions.Single().Kind, Is.EqualTo(IndexActionKind.Reembed));
        Assert.That(IncrementalIndexPlanner.Plan(null, after).Actions.Single().Kind, Is.EqualTo(IndexActionKind.Add));
    }

    [Test]
    public void IncompleteSnapshotsNeverProposeDeletionOrOtherWrites()
    {
        var before = S("r1", C("a", "A"));
        var after = S("r2") with { IsComplete = false };
        Assert.That(IncrementalIndexPlanner.Plan(before, after).CanApply, Is.False);
        Assert.That(IncrementalIndexPlanner.Plan(before, after).Actions, Is.Empty);
        Assert.That(IncrementalIndexPlanner.Plan(before with { IsComplete = false }, S("r2")).CanApply, Is.False);
    }

    [Test]
    public void RejectsInvalidInventories()
    {
        Assert.Throws<ArgumentException>(() => IncrementalIndexPlanner.Plan(null, S("r1", C("a", "A"), C("a", "B"))));
        Assert.Throws<ArgumentException>(() => IncrementalIndexPlanner.Plan(null, S("r1", new IndexChunk("a", "bad"))));
        Assert.Throws<ArgumentException>(() => IncrementalIndexPlanner.Plan(S("r1"), S("r2") with { DocumentId = "other" }));
    }

    [Test]
    public void FingerprintsAndMetadataAreStable()
    {
        var a = C("a", "hello", "meta");
        var b = C("a", "hello", "different");
        Assert.That(a.ContentHash, Is.EqualTo(b.ContentHash));
        Assert.That(a.MetadataHash, Is.Not.EqualTo(b.MetadataHash));
        Assert.That(IncrementalIndexPlanner.Plan(S("1", a), S("2", b)).Actions.Single().Kind,
            Is.EqualTo(IndexActionKind.UpdateMetadata));
    }
}
