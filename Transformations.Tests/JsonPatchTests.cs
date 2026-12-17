using System.Text.Json;
using System.Text.Json.Nodes;
using NUnit.Framework;
using Transformations.Diff;

namespace Transformations.Tests;

[TestFixture]
public sealed class JsonPatchTests
{
    private static void Equivalent(string actual, string expected) =>
        Assert.That(JsonDiff.Compare(actual, expected).Changes, Is.Empty);

    [TestCase("""{"a/b":{"~":null},"list":[1,2,3],"gone":false}""",
        """{"a/b":{"~":42},"list":[9],"new":null}""")]
    [TestCase("""[{"x":1}]""", """[{"x":2},{"z":[null]},3]""")]
    [TestCase("null", """{"":true}""")]
    [TestCase("""{"":false}""", "null")]
    [TestCase("1.00", "1e0")]
    public void CreatesAndAppliesBothDirections(string before, string after)
    {
        var pair = JsonPatch.Create(before, after);
        var forward = JsonPatch.ParseDocument(pair.Forward.ToJson());
        var reverse = JsonPatch.ParseDocument(pair.Reverse.ToJson());
        Equivalent(JsonPatch.Apply(before, forward), after);
        Equivalent(JsonPatch.Apply(after, reverse), before);
    }

    [Test]
    public void RemovesArrayElementsInDescendingOrder()
    {
        var pair = JsonPatch.Create("[1,2,3,4]", "[1]");
        Assert.That(pair.Forward.Operations.Select(o => o.Path), Is.EqualTo(new[] { "/3", "/2", "/1" }));
        Equivalent(JsonPatch.Apply("[1]", pair.Reverse), "[1,2,3,4]");
    }

    [Test]
    public void AppliesStandardOperationsAndPointerEscapes()
    {
        var patch = JsonPatch.ParseDocument("""
            [{"op":"test","path":"/~01","value":1.0},
             {"op":"add","path":"/a/-","value":null},
             {"op":"replace","path":"/a~1b","value":true},
             {"op":"remove","path":"/a/0"}]
            """);
        Equivalent(JsonPatch.Apply("""{"~1":1,"a":[1],"a/b":false}""", patch),
            """{"~1":1,"a":[null],"a/b":true}""");
    }

    [TestCase("""[{"op":"move","from":"/a","path":"/b"}]""")]
    [TestCase("""[{"op":"add","path":"/a"}]""")]
    [TestCase("""[{"op":"remove","path":"/~2"}]""")]
    [TestCase("""[{"op":"remove","path":"/a","op":"add"}]""")]
    public void RejectsInvalidOrUnsupportedPatch(string patch) =>
        Assert.Catch<JsonException>(() => JsonPatch.ParseDocument(patch));

    [Test]
    public void RejectsFailedTestsMissingTargetsAndInvalidIndices()
    {
        var failed = JsonPatch.ParseDocument("""[{"op":"add","path":"/a","value":1},{"op":"test","path":"/a","value":2}]""");
        Assert.Throws<InvalidOperationException>(() => JsonPatch.Apply("{}", failed));
        Assert.Throws<InvalidOperationException>(() => JsonPatch.Apply("[]",
            JsonPatch.ParseDocument("""[{"op":"add","path":"/01","value":1}]""")));
        Assert.Throws<InvalidOperationException>(() => JsonPatch.Apply("{}",
            JsonPatch.ParseDocument("""[{"op":"replace","path":"/missing","value":1}]""")));
        Assert.Throws<InvalidOperationException>(() => JsonPatch.Apply("{}",
            JsonPatch.ParseDocument("""[{"op":"remove","path":""}]""")));
    }

    [Test]
    public void EnforcesLimitsAndRejectsDuplicateProperties()
    {
        Assert.Throws<InvalidOperationException>(() => JsonPatch.Create("[1,2]", "[]", 1));
        Assert.Throws<InvalidOperationException>(() => JsonPatch.Create("{}", JsonSerializer.Serialize(new Dictionary<string, int> { [new string('x', 4096)] = 1 })));
        Assert.That(JsonPatch.Create("{}", "{}", 0).Forward.Operations, Is.Empty);
        Assert.Catch<JsonException>(() => JsonPatch.Create("""{"a":1,"a":2}""", "{}"));
        Assert.Catch<JsonException>(() => JsonPatch.Create(new string(' ', 1_000_001), "{}"));
    }

    [Test]
    public void RoundTripsDeterministicNestedSamples()
    {
        var random = new Random(1742);
        JsonNode? Sample(int depth)
        {
            if (depth == 0) return random.Next(4) switch
            {
                0 => null, 1 => JsonValue.Create(random.Next(10)),
                2 => JsonValue.Create("~/" + random.Next(5)), _ => JsonValue.Create(random.Next(2) == 0)
            };
            if (random.Next(2) == 0)
            {
                var array = new JsonArray();
                for (int i = random.Next(5); i > 0; i--) array.Add(Sample(depth - 1));
                return array;
            }
            var obj = new JsonObject();
            for (int i = random.Next(5); i > 0; i--) obj["k/~" + i] = Sample(depth - 1);
            return obj;
        }
        for (int i = 0; i < 100; i++)
        {
            string before = Sample(3)?.ToJsonString() ?? "null";
            string after = Sample(3)?.ToJsonString() ?? "null";
            var pair = JsonPatch.Create(before, after);
            Equivalent(JsonPatch.Apply(before, pair.Forward), after);
            Equivalent(JsonPatch.Apply(after, pair.Reverse), before);
        }
    }
}
