using NUnit.Framework;
using Transformations.Diff.Schema;

namespace Transformations.Tests;

[TestFixture]
public sealed class LocalSchemaReferenceTests
{
    [Test]
    public void ResolvesLocalDefinitionsAndChecksTheirConstraints()
    {
        const string oldSchema = """{"$defs":{"Id":{"type":"integer","minimum":1}},"type":"object","properties":{"id":{"$ref":"#/$defs/Id"}}}""";
        const string newSchema = """{"$defs":{"Identifier":{"type":"integer","minimum":2}},"type":"object","properties":{"id":{"$ref":"#/$defs/Identifier"}}}""";
        var result = JsonSchemaDiff.Compare(oldSchema, newSchema);
        Assert.That(result.Compatibility, Is.EqualTo(SchemaCompatibility.PotentiallyBreaking));
        Assert.That(result.Findings.Any(f => f.Path.Contains("/properties/id")), Is.True);
        Assert.That(JsonSchemaDiff.Compare(oldSchema, newSchema, new() { Direction = SchemaCompatibilityDirection.Responses }).Compatibility,
            Is.EqualTo(SchemaCompatibility.Compatible));
    }

    [Test]
    public void ResolvesEscapedAndPercentEncodedPointers()
    {
        const string reference = """{"$defs":{"a/b~ c":{"type":"string"}},"$ref":"#/$defs/a~1b~0%20c"}""";
        Assert.That(JsonSchemaDiff.Compare(reference, """{"type":"string"}""").Compatibility, Is.EqualTo(SchemaCompatibility.Compatible));
    }

    [TestCase("""{"$ref":"https://example.com/schema"}""")]
    [TestCase("""{"$ref":"#/$defs/missing"}""")]
    [TestCase("""{"$ref":"#"}""")]
    [TestCase("""{"$defs":{"node":{"$ref":"#/$defs/node"}},"$ref":"#/$defs/node"}""")]
    [TestCase("""{"$id":"https://example.com/root","$defs":{"x":{"type":"string"}},"$ref":"#/$defs/x"}""")]
    [TestCase("""{"$defs":{"x":{"type":"string"}},"$ref":"#/$defs/x","minLength":2}""")]
    [TestCase("""{"$ref":"#anchor"}""")]
    [TestCase("""{"$ref":"#/%ZZ"}""")]
    public void ReportsUnsupportedOrUnresolvedReferencesAsUnknown(string schema)
    {
        Assert.That(JsonSchemaDiff.Compare(schema, schema).Compatibility, Is.EqualTo(SchemaCompatibility.Unknown));
    }

    [Test]
    public void ResolvesRepeatedReferencesWithoutTreatingThemAsCycles()
    {
        const string schema = """{"$defs":{"s":{"type":"string"}},"type":"object","properties":{"a":{"$ref":"#/$defs/s"},"b":{"$ref":"#/$defs/s"}}}""";
        const string inline = """{"type":"object","properties":{"a":{"type":"string"},"b":{"type":"string"}}}""";
        Assert.That(JsonSchemaDiff.Compare(schema, inline).Compatibility, Is.EqualTo(SchemaCompatibility.Compatible));
    }
}