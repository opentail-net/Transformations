using NUnit.Framework;
using Transformations;

namespace Transformations.Tests;

[TestFixture]
public class ResearchEvidenceHelpersTests
{
    [Test]
    public void ProvenanceManifest_IsDeterministicAndUnknownIsNotZero()
    {
        var a = ProvenanceManifest.CreateText("a,b\n1,2", source: "fixture", rowCount: null, schemaColumns: new[] { "a", "b" });
        var b = ProvenanceManifest.CreateText("a,b\n1,2", source: "fixture", rowCount: null, schemaColumns: new[] { "a", "b" });
        var zero = ProvenanceManifest.CreateText("a,b\n1,2", source: "fixture", rowCount: 0, schemaColumns: new[] { "a", "b" });
        Assert.That(a.ManifestSha256, Is.EqualTo(b.ManifestSha256));
        Assert.That(a.RowCount, Is.Null);
        Assert.That(a.ManifestSha256, Is.Not.EqualTo(zero.ManifestSha256));
        Assert.That(a.VerifyContent(System.Text.Encoding.UTF8.GetBytes("a,b\n1,2")), Is.True);
        Assert.That(a.VerifyContent(System.Text.Encoding.UTF8.GetBytes("changed")), Is.False);
    }

    [Test]
    public void DenominatorCounter_CountsAndFlagsUncountedSensitivity()
    {
        var result = DenominatorCounter.Count(
            new[]{"a","b"}, new[]{"5d","20d"}, new[]{"all"},
            new[]{ new DenominatorSensitivity("fixed-quarter", 4, Declared:false),
                   new DenominatorSensitivity("costs", 3, Declared:true) });
        Assert.That(result.PrimaryCells, Is.EqualTo(4));
        Assert.That(result.TotalClaimedCells, Is.EqualTo(7));
        Assert.That(result.IsValid, Is.False);
        Assert.That(result.UncountedSensitivities, Is.EqualTo(new[]{"fixed-quarter"}));
    }

    [Test]
    public void DenominatorCounter_RejectsDuplicates()
    {
        var result = DenominatorCounter.Count(new[]{"a","a"}, new[]{"5d"}, new[]{"all"});
        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void PointInTimeGuard_PeriodEndAloneIsNotKnowledge()
    {
        var result = PointInTimeGuard.Evaluate(new DateOnly(2025,1,10),
            new PointInTimeFact(PeriodEnd: new DateOnly(2024,12,31)));
        Assert.That(result.Allowed, Is.False);
        Assert.That(result.KnownFrom, Is.Null);
    }

    [Test]
    public void PointInTimeGuard_AllowsFiledFactAndReportsLag()
    {
        var result = PointInTimeGuard.Evaluate(new DateOnly(2025,3,1),
            new PointInTimeFact(PeriodEnd: new DateOnly(2024,12,31), FiledOn: new DateOnly(2025,2,15)));
        Assert.That(result.Allowed, Is.True);
        Assert.That(result.KnownFrom, Is.EqualTo(new DateOnly(2025,2,15)));
        Assert.That(result.FilingLagDays, Is.EqualTo(46));
    }

    [Test]
    public void PointInTimeGuard_RefusesFutureAndRestatementVintage()
    {
        var future = PointInTimeGuard.Evaluate(new DateOnly(2025,1,1),
            new PointInTimeFact(FiledOn: new DateOnly(2025,2,1)));
        var restated = PointInTimeGuard.Evaluate(new DateOnly(2025,1,1),
            new PointInTimeFact(FiledOn: new DateOnly(2024,6,1), VintageOn: new DateOnly(2025,6,1), IsRestatement:true));
        Assert.That(future.Allowed, Is.False);
        Assert.That(restated.Allowed, Is.False);
    }
}
