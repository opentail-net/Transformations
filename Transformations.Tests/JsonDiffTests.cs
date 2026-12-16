using System.Text.Json;
using NUnit.Framework;
using Transformations.Diff;

namespace Transformations.Diff.Tests;

[TestFixture]
public sealed class JsonDiffTests
{

    [TestCase("1e2147483648", "10e2147483647")]
    [TestCase("1e-999999999999", "10e-1000000000000")]
    public void ComparesLargeExponentsWithoutRounding(string before, string after)
    {
        Assert.That(JsonDiff.Compare(before, after).Changes, Is.Empty);
    }


    [Test]
    public void ReportsNestedChangesWithPointersAndValues()
    {
        var result = JsonDiff.Compare(
            """{"Customer":{"Address":{"Postcode":"IP1 2AB"}}}""",
            """{"Customer":{"Address":{"Postcode":"IP1 3CD"},"VatNumber":"GB123"}}""",
            new JsonDiffOptions { IncludeValues = true });

        Assert.That(result.IsComplete, Is.True);
        Assert.That(result.Changes, Is.EqualTo(new[]
        {
            new JsonChange(JsonChangeKind.Changed, "/Customer/Address/Postcode", "\"IP1 2AB\"", "\"IP1 3CD\""),
            new JsonChange(JsonChangeKind.Added, "/Customer/VatNumber", null, "\"GB123\"")
        }));
    }

    [TestCase("""{"a":1,"b":2}""", """{ "b":2, "a":1.0 }""")]
    [TestCase("""{"n":-0}""", """{"n":0.00}""")]
    [TestCase("""{"n":1000}""", """{"n":1e3}""")]
    [TestCase("""{"n":1e9999}""", """{"n":10e9998}""")]
    [TestCase("""{"s":"\u0061"}""", """{"s":"a"}""")]
    [TestCase("""[{"x":1},null]""", """[{"x":1.00},null]""")]
    public void EquivalentJsonHasNoChanges(string before, string after)
    {
        var result = JsonDiff.Compare(before, after);
        Assert.That(result.IsComplete, Is.True);
        Assert.That(result.Changes, Is.Empty);
    }

    [TestCase("9007199254740992", "9007199254740993")]
    [TestCase("1.00000000000000000000000000001", "1.00000000000000000000000000002")]
    [TestCase("1e9999", "1e10000")]
    [TestCase("\"Abc\"", "\"abc\"")]
    [TestCase("\"2019-11-27\"", "\"2019-11-27T00:00:00\"")]
    [TestCase("true", "false")]
    [TestCase("null", "{}")]
    [TestCase("[1]", "{\"x\":1}")]
    public void ReportsExactRootChanges(string before, string after)
    {
        var result = JsonDiff.Compare(before, after, new JsonDiffOptions { IncludeValues = true });
        Assert.That(result.Changes, Is.EqualTo(new[] { new JsonChange(JsonChangeKind.Changed, "", before, after) }));
    }

    [Test]
    public void DistinguishesMissingFromNullAndReportsSubtreesOnce()
    {
        var result = JsonDiff.Compare("""{"old":null,"keep":null}""",
            """{"new":{"a":[1,2]},"keep":null}""", new JsonDiffOptions { IncludeValues = true });
        Assert.That(result.Changes, Is.EqualTo(new[]
        {
            new JsonChange(JsonChangeKind.Added, "/new", null, """{"a":[1,2]}"""),
            new JsonChange(JsonChangeKind.Removed, "/old", "null", null)
        }));
    }

    [Test]
    public void EscapesPointersAndSortsProperties()
    {
        var result = JsonDiff.Compare("""{"a/b":{"~key":1},"":0,"z":0}""",
            """{"z":1,"":1,"a/b":{"~key":2}}""");
        Assert.That(result.Changes.Select(c => c.Path), Is.EqualTo(new[] { "/", "/a~1b/~0key", "/z" }));
        Assert.That(result.Changes.All(c => c.Before is null && c.After is null), Is.True);
    }

    [Test]
    public void ComparesArraysPositionally()
    {
        var result = JsonDiff.Compare("[1,2,3]", "[1,9,2,3]", new JsonDiffOptions { IncludeValues = true });
        Assert.That(result.Changes, Is.EqualTo(new[]
        {
            new JsonChange(JsonChangeKind.Changed, "/1", "2", "9"),
            new JsonChange(JsonChangeKind.Changed, "/2", "3", "2"),
            new JsonChange(JsonChangeKind.Added, "/3", null, "3")
        }));
        Assert.That(JsonDiff.Compare("[1,2]", "[1]").Changes.Single().Kind, Is.EqualTo(JsonChangeKind.Removed));
    }

    [TestCase("{")]
    [TestCase("""{"x":1,"x":2}""")]
    [TestCase("""{"a":[{"x":1,"x":2}]}""")]
    public void RejectsInvalidOrAmbiguousInput(string input)
    {
        Assert.Catch<JsonException>(() => JsonDiff.Compare(input, "{}"));
        Assert.Catch<JsonException>(() => JsonDiff.Compare("{}", input));
    }

    [Test]
    public void RejectsUndefinedAndInvalidOptions()
    {
        using var document = JsonDocument.Parse("{}");
        Assert.Throws<JsonException>(() => JsonDiff.Compare(default(JsonElement), document.RootElement));
        Assert.Throws<ArgumentOutOfRangeException>(() => JsonDiff.Compare("{}", "{}", new() { MaxDepth = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => JsonDiff.Compare("{}", "{}", new() { MaxDepth = 257 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => JsonDiff.Compare("{}", "{}", new() { MaxChanges = -1 }));
        Assert.Throws<ArgumentNullException>(() => JsonDiff.Compare(null!, "{}"));
    }

    [Test]
    public void RejectsOversizedNumbers()
    {
        Assert.Throws<JsonException>(() => JsonDiff.Compare(new string('1', 4097), "0"));
    }

    [Test]
    public void ReportsLimitsEvenWhenNoChangesWereEmitted()
    {
        var depth = JsonDiff.Compare("""{"a":{"b":1}}""", """{"a":{"b":2}}""", new() { MaxDepth = 0 });
        Assert.That(depth.Changes, Is.Empty);
        Assert.That(depth.IsComplete, Is.False);
        Assert.That(depth.StopReason, Is.EqualTo(JsonDiffStopReason.MaxDepth));
        var count = JsonDiff.Compare("1", "2", new() { MaxChanges = 0 });
        Assert.That(count.Changes, Is.Empty);
        Assert.That(count.StopReason, Is.EqualTo(JsonDiffStopReason.MaxChanges));
        Assert.That(JsonDiff.Compare("""{"a":{"b":1}}""", """{"a":{"b":1.0}}""", new() { MaxDepth = 0 }).IsComplete, Is.True);
    }

    [Test]
    public void ChangeLimitOnlyStopsWhenAnotherChangeExists()
    {
        var options = new JsonDiffOptions { MaxChanges = 1 };
        var complete = JsonDiff.Compare("""{"a":1,"b":1}""", """{"a":2,"b":1}""", options);
        var partial = JsonDiff.Compare("""{"a":1,"b":1}""", """{"a":2,"b":2}""", options);
        Assert.That(complete.IsComplete, Is.True);
        Assert.That(partial.IsComplete, Is.False);
        Assert.That(partial.StopReason, Is.EqualTo(JsonDiffStopReason.MaxChanges));
        Assert.That(partial.Changes.Single().Path, Is.EqualTo("/a"));
    }

    [Test]
    public void ElementOverloadAndFormatterRespectValueOptIn()
    {
        JsonDiffResult result;
        using (var before = JsonDocument.Parse("""{"a\nb":"old"}"""))
        using (var after = JsonDocument.Parse("""{"a\nb":"new"}"""))
            result = JsonDiff.Compare(before.RootElement, after.RootElement, new() { IncludeValues = true });

        Assert.That(JsonDiffFormatter.Format(result), Does.Not.Contain("old"));
        Assert.That(JsonDiffFormatter.Format(result, true), Does.Contain("Old: \"old\"").And.Contain("New: \"new\""));
        Assert.That(JsonDiffFormatter.Format(result), Does.Contain("\\n"));
        Assert.That(JsonDiffFormatter.Format(JsonDiff.Compare("1", "2", new() { MaxChanges = 0 })),
            Does.Contain("Comparison incomplete: MaxChanges"));
    }
}
