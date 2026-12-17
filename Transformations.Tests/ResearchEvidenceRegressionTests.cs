using System.Text;
using System.Text.Json;
using NUnit.Framework;
using Transformations;

namespace Transformations.Tests;

[TestFixture]
public sealed class ResearchEvidenceRegressionTests
{
    [Test]
    public void RestatementUsesVintageAndRejectsMissingAvailability()
    {
        var decision = new DateOnly(2025, 6, 1);
        var original = new DateOnly(2025, 2, 1);
        var vintage = new DateOnly(2025, 5, 1);
        var allowed = PointInTimeGuard.Evaluate(decision,
            new PointInTimeFact(FiledOn: original, VintageOn: vintage, IsRestatement: true));
        var missing = PointInTimeGuard.Evaluate(decision,
            new PointInTimeFact(FiledOn: original, IsRestatement: true));
        var future = PointInTimeGuard.Evaluate(decision,
            new PointInTimeFact(FiledOn: original, VintageOn: decision.AddDays(1), IsRestatement: true));
        var inconsistent = PointInTimeGuard.Evaluate(decision,
            new PointInTimeFact(FiledOn: original, VintageOn: original.AddDays(-1), IsRestatement: true));
        Assert.That(allowed.Allowed, Is.True);
        Assert.That(allowed.KnownFrom, Is.EqualTo(vintage));
        Assert.That(missing.Allowed, Is.False);
        Assert.That(missing.KnownFrom, Is.Null);
        Assert.That(future.Allowed, Is.False);
        Assert.That(future.KnownFrom, Is.EqualTo(decision.AddDays(1)));
        Assert.That(inconsistent.Allowed, Is.False);
        Assert.That(inconsistent.KnownFrom, Is.EqualTo(original));
    }

    [Test]
    public void ProvenanceSeparatesFieldsAndPreservesVersionAndNulls()
    {
        var a = ProvenanceManifest.CreateText("data", schemaColumns: ["a\nb", "c"]);
        var b = ProvenanceManifest.CreateText("data", schemaColumns: ["a", "b\nc"]);
        var literal = ProvenanceManifest.CreateText("data", source: "unknown", schemaColumns: ["a\nb", "c"]);
        var empty = ProvenanceManifest.CreateText("data", schemaColumns: []);
        var absent = ProvenanceManifest.CreateText("data");
        var version = ProvenanceManifest.CreateText("data", definitionVersion: "unknown");
        Assert.That(a.FingerprintVersion, Is.EqualTo(2));
        Assert.That(a.SchemaSha256, Is.Not.EqualTo(b.SchemaSha256));
        Assert.That(a.ManifestSha256, Is.Not.EqualTo(b.ManifestSha256));
        Assert.That(a.ManifestSha256, Is.Not.EqualTo(literal.ManifestSha256));
        Assert.That(empty.ManifestSha256, Is.Not.EqualTo(absent.ManifestSha256));
        Assert.That(version.ManifestSha256, Is.Not.EqualTo(absent.ManifestSha256));
        Assert.That(a.ManifestSha256, Is.EqualTo(ProvenanceManifest.CreateText("data", schemaColumns: ["a\nb", "c"]).ManifestSha256));
        var old = JsonSerializer.Deserialize<ProvenanceManifest>("""{"ContentSha256":"old","ManifestSha256":"old"}""");
        Assert.That(old!.FingerprintVersion, Is.EqualTo(1));
        Assert.Throws<EncoderFallbackException>(() => ProvenanceManifest.CreateText("data", source: "\ud800"));
    }

    [TestCase(0, 25.0)]
    [TestCase(500, 50.0)]
    [TestCase(1000, 100.0)]
    [TestCase(1100, 100.0)]
    public void CopyProgressUsesRemainingLength(int position, double expectedFirstRead)
    {
        using var source = new MemoryStream(new byte[1000]);
        source.Position = position;
        using var destination = new MemoryStream();
        var progress = new List<double>();
        source.CopyToWithProgress(destination, progress.Add, 250);
        Assert.That(progress[0], Is.Zero);
        Assert.That(progress[^1], Is.EqualTo(100));
        if (position < 1000)
            Assert.That(progress[1], Is.EqualTo(expectedFirstRead));
        else
            Assert.That(destination.Length, Is.Zero);
        Assert.That(destination.Length, Is.EqualTo(Math.Max(0, 1000 - position)));
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void RetryRejectsNonFiniteJitter(double jitter)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Resilience.Retry(() => { }, 1, TimeSpan.Zero, jitter));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await Resilience.RetryAsync(() => Task.CompletedTask, 1, TimeSpan.Zero, jitter));
    }

    [Test]
    public void DocumentedRetryCallbackAcceptsContext()
    {
        int attempts = 0;
        int callbackAttempt = 0;
        Resilience.RetryAsync(() => ++attempts == 1 ? Task.FromException(new IOException()) : Task.CompletedTask,
            retryCount: 1, initialDelay: TimeSpan.Zero, retryOnExceptions: null, failFastExceptions: null,
            jitterFactor: 0.25, onRetryAsync: context =>
            {
                callbackAttempt = context.AttemptNumber;
                return Task.CompletedTask;
            }).GetAwaiter().GetResult();
        Assert.That(callbackAttempt, Is.EqualTo(1));
        Assert.That(attempts, Is.EqualTo(2));
    }
}
