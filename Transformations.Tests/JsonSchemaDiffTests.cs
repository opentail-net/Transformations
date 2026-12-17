using System.Text.Json;
using NUnit.Framework;
using Transformations.Diff.Schema;

namespace Transformations.Tests;

[TestFixture]
public sealed class JsonSchemaDiffTests
{
    private static SchemaCompatibility Assess(string before, string after,
        SchemaCompatibilityDirection direction = SchemaCompatibilityDirection.Requests) =>
        JsonSchemaDiff.Compare(before, after, new() { Direction = direction }).Compatibility;

    [TestCase("""{"type":"integer"}""", """{"type":"number"}""", SchemaCompatibility.Compatible)]
    [TestCase("""{"type":"number"}""", """{"type":"integer"}""", SchemaCompatibility.PotentiallyBreaking)]
    [TestCase("""{"type":["string","null"]}""", """{"type":"string"}""", SchemaCompatibility.PotentiallyBreaking)]
    [TestCase("""{"enum":["a","b"]}""", """{"enum":["b","a","c"]}""", SchemaCompatibility.Compatible)]
    [TestCase("""{"enum":["a","b"]}""", """{"const":"a"}""", SchemaCompatibility.PotentiallyBreaking)]
    [TestCase("""{"minimum":1.0}""", """{"minimum":1e0}""", SchemaCompatibility.Compatible)]
    [TestCase("""{"type":"string","minLength":2}""", """{"type":"string","minLength":3}""", SchemaCompatibility.PotentiallyBreaking)]
    [TestCase("""{"type":"number","maximum":10}""", """{"type":"number","maximum":20}""", SchemaCompatibility.Compatible)]
    [TestCase("false", "true", SchemaCompatibility.Compatible)]
    [TestCase("true", "false", SchemaCompatibility.PotentiallyBreaking)]
    public void AssessesSupportedConstraints(string before, string after, SchemaCompatibility expected)
        => Assert.That(Assess(before, after), Is.EqualTo(expected));

    [Test]
    public void DirectionChangesTheResult()
    {
        const string before = """{"type":"object","properties":{"email":{"type":"string"}}}""";
        const string after = """{"type":"object","properties":{"email":{"type":"string"}},"required":["email"]}""";
        var request = JsonSchemaDiff.Compare(before, after);
        var response = JsonSchemaDiff.Compare(before, after, new() { Direction = SchemaCompatibilityDirection.Responses });
        Assert.That(request.Compatibility, Is.EqualTo(SchemaCompatibility.PotentiallyBreaking));
        Assert.That(request.Findings.Any(f => f.Path == "/required"), Is.True);
        Assert.That(response.Compatibility, Is.EqualTo(SchemaCompatibility.Compatible));
        Assert.That(request.Structure.Changes.Single().Path, Is.EqualTo("/required"));
    }

    [Test]
    public void OptionalPropertyCanConstrainAnOpenObject()
    {
        const string open = """{"type":"object"}""";
        const string typed = """{"type":"object","properties":{"age":{"type":"integer"}}}""";
        Assert.That(Assess(open, typed), Is.EqualTo(SchemaCompatibility.PotentiallyBreaking));
        const string closed = """{"type":"object","additionalProperties":false}""";
        const string extended = """{"type":"object","additionalProperties":false,"properties":{"age":{"type":"integer"}}}""";
        Assert.That(Assess(closed, extended), Is.EqualTo(SchemaCompatibility.Compatible));
        Assert.That(Assess(extended, closed), Is.EqualTo(SchemaCompatibility.PotentiallyBreaking));
    }

    [Test]
    public void ChecksNestedItemsAndEscapedPropertyNames()
    {
        const string before = """{"type":"array","items":{"type":"object","properties":{"a/b":{"type":"string","maxLength":10}}}}""";
        const string after = """{"type":"array","items":{"type":"object","properties":{"a/b":{"type":"string","maxLength":5}}}}""";
        var result = JsonSchemaDiff.Compare(before, after);
        Assert.That(result.Compatibility, Is.EqualTo(SchemaCompatibility.PotentiallyBreaking));
        Assert.That(result.Findings.Single().Path, Is.EqualTo("/items/properties/a~1b/maxLength"));
        Assert.That(result.Structure.Changes.Single().Path, Is.EqualTo("/items/properties/a~1b/maxLength"));
    }

    [TestCase("""{"$ref":"https://example.org/schema"}""")]
    [TestCase("""{"type":"string","pattern":"^[a-z]+$"}""")]
    [TestCase("""{"type":"string","format":"email"}""")]
    [TestCase("""{"anyOf":[{"type":"string"},{"type":"null"}]}""")]
    [TestCase("""{"$schema":"http://json-schema.org/draft-07/schema#"}""")]
    [TestCase("""{"additionalProperties":{"type":"string"}}""")]
    [TestCase("""{"const":{"x":1}}""")]
    [TestCase("""{"minimum":1e-1000}""")]
    public void UnsupportedRulesRemainUnknownEvenForIdenticalDocuments(string schema)
    {
        var result = JsonSchemaDiff.Compare(schema, schema);
        Assert.That(result.Compatibility, Is.EqualTo(SchemaCompatibility.Unknown));
        Assert.That(result.Findings, Is.Not.Empty);
        Assert.That(result.Structure.Changes, Is.Empty);
    }

    [Test]
    public void AnnotationsDoNotAffectValidationCompatibility()
    {
        var result = JsonSchemaDiff.Compare("""{"type":"string","title":"Old"}""",
            """{"type":"string","title":"New"}""", new() { IncludeValues = true });
        Assert.That(result.Compatibility, Is.EqualTo(SchemaCompatibility.Compatible));
        Assert.That(result.Structure.Changes.Single().Before, Is.EqualTo("\"Old\""));
    }

    [Test]
    public void ZeroMinimumDoesNotNarrowUnboundedSizes()
    {
        Assert.That(Assess("""{"type":"string"}""", """{"type":"string","minLength":0}"""),
            Is.EqualTo(SchemaCompatibility.Compatible));
        Assert.That(Assess("""{"type":"array"}""", """{"type":"array","minItems":0}"""),
            Is.EqualTo(SchemaCompatibility.Compatible));
    }

    [Test]
    public void CompatibleResultsPreserveSampleInstancesAccordingToExistingValidator()
    {
        string[] schemas =
        [
            "true", "false", """{"type":"integer"}""", """{"type":"number"}""",
            """{"type":"string","minLength":2}""", """{"enum":["a","bb"]}""",
            """{"type":["string","null"]}""", """{"type":"number","minimum":0}""",
            """{"type":"array","items":{"type":"integer"}}""",
            """{"type":"array","items":{"type":"number"},"maxItems":2}""",
            """{"type":"object","additionalProperties":false}""",
            """{"type":"object","properties":{"x":{"type":"integer"}},"additionalProperties":false}""",
            """{"type":"object","properties":{"x":{"type":"number"}},"required":["x"]}""",
            """{"type":"object","properties":{"x":false}}"""
        ];
        string[] instances =
        [
            "null", "true", "false", "-1", "0", "1.5", "\"a\"", "\"bb\"", "[]", "[1]",
            "[1.5]", "[1,2,3]", "{}", """{"x":1}""", """{"x":1.5}""",
            """{"x":"a"}""", """{"y":1}"""
        ];
        var accepted = schemas.Select(schema => instances.Select(instance =>
            Transformations.Text.JsonSchemaValidator.ValidateJson(instance, schema)).ToArray()).ToArray();
        Assert.That(accepted[1].Any(v => v), Is.False, "The independent validator must reject false schemas.");
        for (int i = 0; i < schemas.Length; i++)
            for (int j = 0; j < schemas.Length; j++)
            {
                if (Assess(schemas[i], schemas[j]) != SchemaCompatibility.Compatible) continue;
                for (int k = 0; k < instances.Length; k++)
                    Assert.That(!accepted[i][k] || accepted[j][k], Is.True,
                        $"Invalid inclusion: {schemas[i]} -> {schemas[j]} for {instances[k]}");
            }
    }

    [Test]
    public void LimitsAndInvalidInputsAreExplicit()
    {
        var limited = JsonSchemaDiff.Compare("""{"type":"string"}""", """{"type":"number"}""", new() { MaxChanges = 0 });
        Assert.That(limited.Structure.IsComplete, Is.False);
        Assert.That(limited.Compatibility, Is.EqualTo(SchemaCompatibility.Unknown));
        Assert.Catch<JsonException>(() => JsonSchemaDiff.Compare("""{"type":"string","type":"number"}""", "{}"));
        Assert.Catch<JsonException>(() => JsonSchemaDiff.Compare("""{"required":[1]}""", "{}"));
        Assert.Catch<JsonException>(() => JsonSchemaDiff.Compare("""{"type":"nonsense"}""", "{}"));
        Assert.Throws<ArgumentOutOfRangeException>(() => JsonSchemaDiff.Compare("{}", "{}", new() { MaxChanges = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => JsonSchemaDiff.Compare("{}", "{}", new() { Direction = (SchemaCompatibilityDirection)99 }));
    }
}
