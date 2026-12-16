using NUnit.Framework;
using Transformations.Diff.Markdown;

namespace Transformations.Tests;

[TestFixture]
public sealed class MarkdownDiffTests
{
    [Test]
    public void ReportsContentRenameAndMovement()
    {
        var result = MarkdownDiff.Compare(
            "# A\nAlpha\n# B\nBeta\n# C\nGamma",
            "# C\nGamma\n# A\nChanged\n# Bee\nBeta",
            new() { IncludeContent = true });
        Assert.That(result.IsComplete, Is.True);
        Assert.That(result.Changes.Single(c => c.After?.Title == "A").Kind, Is.EqualTo(MarkdownChangeKind.Content));
        var renamed = result.Changes.Single(c => c.After?.Title == "Bee");
        Assert.That(renamed.Kind.HasFlag(MarkdownChangeKind.Renamed), Is.True);
        Assert.That(renamed.MatchedByContent, Is.True);
        Assert.That(result.Changes.Single(c => c.After?.Title == "C").Kind.HasFlag(MarkdownChangeKind.Moved), Is.True);
    }

    [Test]
    public void InsertionDoesNotMarkFollowingSectionsAsMoved()
    {
        var result = MarkdownDiff.Compare("# A\nOne\n# B\nTwo", "# New\nIntro\n# A\nOne\n# B\nTwo");
        Assert.That(result.Changes.Count, Is.EqualTo(1));
        Assert.That(result.Changes[0].Kind, Is.EqualTo(MarkdownChangeKind.Added));
        Assert.That(result.Changes[0].After!.Title, Is.EqualTo("New"));
    }

    [Test]
    public void ReportsReparentingWithoutMovingChildrenTwice()
    {
        var result = MarkdownDiff.Compare(
            "# A\n## Child\nText\n# B\nOther",
            "# A\n# B\nOther\n## Child\nText");
        Assert.That(result.Changes.Single(c => c.After?.Title == "Child").Kind.HasFlag(MarkdownChangeKind.Moved), Is.True);
        Assert.That(result.Changes.All(c => c.BeforeContent is null && c.AfterContent is null), Is.True);
    }

    [Test]
    public void HandlesDuplicateHeadingsConservatively()
    {
        var result = MarkdownDiff.Compare("# Same\nOne\n# Same\nTwo", "# Same\nTwo\n# Same\nOne");
        Assert.That(result.Changes.Any(c => c.Kind.HasFlag(MarkdownChangeKind.Moved)), Is.True);
        var ambiguous = MarkdownDiff.Compare("# Same\nX\n# Same\nX", "# Same\nY\n# Same\nZ");
        Assert.That(ambiguous.Changes.Count(c => c.Kind == MarkdownChangeKind.Removed), Is.EqualTo(2));
        Assert.That(ambiguous.Changes.Count(c => c.Kind == MarkdownChangeKind.Added), Is.EqualTo(2));
    }

    [Test]
    public void ReportsNormalizationAndLimits()
    {
        var formatting = MarkdownDiff.Compare("# A\nline  \nnext", "# A\nline\nnext");
        Assert.That(formatting.SourceTextDiffers, Is.True);
        Assert.That(formatting.Changes, Is.Empty);
        var limited = MarkdownDiff.Compare("# A\nold", "# A\nnew", new() { MaxChanges = 0 });
        Assert.That(limited.IsComplete, Is.False);
        Assert.Throws<ArgumentOutOfRangeException>(() => MarkdownDiff.Compare("", "", new() { MaxChanges = -1 }));
    }

    [Test]
    public void PrefaceIsNotAParentOfHeadings()
    {
        var result = MarkdownDiff.Compare("Intro\n\n# A\nOne", "New intro\n\n# A\nOne");
        Assert.That(result.Changes.Single().Before!.Path, Is.EqualTo("/Introduction"));
    }
}
