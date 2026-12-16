using NUnit.Framework;
using Transformations.Diff;

namespace Transformations.Tests;

[TestFixture]
public sealed class JsonPayloadDiffTests
{
    [Test]
    public void MatchesRecordsByKeyAndIgnoresVolatileFields()
    {
        var options = new JsonPayloadDiffOptions
        {
            ArrayKeys = [new("/items", "id")],
            IgnorePaths = ["/requestId", "/items/*/updatedAt"],
            IncludeValues = true
        };
        var result = JsonPayloadDiff.Compare(
            """{"requestId":"a","items":[{"id":"a","v":1,"updatedAt":"x"},{"id":"b","v":2,"updatedAt":"x"}]}""",
            """{"requestId":"b","items":[{"id":"b","v":3,"updatedAt":"y"},{"id":"a","v":1,"updatedAt":"y"}]}""", options);
        Assert.That(result.IsComplete, Is.True);
        Assert.That(result.Changes, Is.EqualTo(new[]
        {
            new JsonPayloadChange(JsonChangeKind.Changed, "/items/1/v", "/items/0/v", "2", "3", false)
        }));
    }

    [Test]
    public void ReportsKeyedAddsRemovalsAndShapeChanges()
    {
        var result = JsonPayloadDiff.Compare(
            """{"items":[{"id":"a","v":1},{"id":"b","v":2}],"flag":true}""",
            """{"items":[{"id":"c","v":3},{"id":"b","v":"2"}],"flag":false,"new":null}""",
            new() { ArrayKeys = [new("/items", "id")] });
        Assert.That(result.Changes.Select(c => (c.Kind, c.BeforePath, c.AfterPath, c.PossibleShapeChange)),
            Is.EqualTo(new[]
            {
                (JsonChangeKind.Changed, (string?)"/flag", (string?)"/flag", false),
                (JsonChangeKind.Removed, "/items/0", null, false),
                (JsonChangeKind.Changed, "/items/1/v", "/items/1/v", true),
                (JsonChangeKind.Added, null, "/items/0", false),
                (JsonChangeKind.Added, null, "/new", true)
            }));
    }

    [TestCase("""[{"id":"a"},{"id":"a"}]""")]
    [TestCase("""[{"id":1}]""")]
    [TestCase("""[{}]""")]
    public void RejectsAmbiguousIdentities(string json)
    {
        Assert.Throws<InvalidOperationException>(() =>
            JsonPayloadDiff.Compare(json, "[]", new() { ArrayKeys = [new("", "id")] }));
    }

    [Test]
    public void ValidatesPoliciesAndInput()
    {
        Assert.Throws<ArgumentException>(() => JsonPayloadDiff.Compare("{}", "{}",
            new() { IgnorePaths = ["not-a-pointer"] }));
        Assert.Throws<ArgumentException>(() => JsonPayloadDiff.Compare("{}", "{}",
            new() { IgnorePaths = ["/bad~2"] }));
        Assert.Throws<ArgumentException>(() => JsonPayloadDiff.Compare("{}", "{}",
            new() { ArrayKeys = [new("/a/*", "id"), new("/a/0", "id")] }));
        Assert.Catch<System.Text.Json.JsonException>(() => JsonPayloadDiff.Compare("""{"a":1,"a":2}""", "{}"));
        Assert.Throws<ArgumentOutOfRangeException>(() => JsonPayloadDiff.Compare("{}", "{}", new() { MaxChanges = -1 }));
    }

    [Test]
    public void DoesNotCaptureIgnoredContainerValues()
    {
        var result = JsonPayloadDiff.Compare("{}", """{"new":{"secret":"hidden"},"plain":"visible"}""",
            new() { IgnorePaths = ["/new/secret"], IncludeValues = true });
        Assert.That(result.Changes.Single(c => c.AfterPath == "/new").After, Is.Null);
        Assert.That(result.Changes.Single(c => c.AfterPath == "/plain").After, Is.EqualTo("\"visible\""));
    }

    [Test]
    public void ReportsIncompleteAndPreservesPointerEscapes()
    {
        var result = JsonPayloadDiff.Compare("""{"a/b":1,"~":1}""", """{"a/b":2,"~":2}""",
            new() { MaxChanges = 1 });
        Assert.That(result.Changes.Single().AfterPath, Is.EqualTo("/a~1b"));
        Assert.That(result.StopReason, Is.EqualTo(JsonDiffStopReason.MaxChanges));
        Assert.That(JsonPayloadDiff.Compare("""{"a":{"b":1}}""", """{"a":{"b":2}}""",
            new() { MaxDepth = 0 }).StopReason, Is.EqualTo(JsonDiffStopReason.MaxDepth));
    }
}
