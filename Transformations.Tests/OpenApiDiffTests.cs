using System.Text.Json;
using System.Text.Json.Nodes;
using NUnit.Framework;
using Transformations.Diff.OpenApi;
using Transformations.Diff.Schema;

namespace Transformations.Tests;

[TestFixture]
public sealed class OpenApiDiffTests
{
    private const string Document = """
        {
          "openapi":"3.1.0",
          "info":{"title":"Customers","version":"1"},
          "paths":{
            "/customers/{id}":{
              "parameters":[{"in":"path","name":"id","required":true,"schema":{"type":"string"}}],
              "post":{
                "parameters":[{"in":"query","name":"limit","schema":{"type":"integer","minimum":1}}],
                "requestBody":{"required":false,"content":{"application/json":{"schema":{"type":"object","properties":{"name":{"type":"string"}}}}}},
                "responses":{"200":{"description":"OK","content":{"application/json":{"schema":{"type":"string"}}}}}
              }
            }
          }
        }
        """;

    private static JsonObject Copy() => JsonNode.Parse(Document)!.AsObject();
    private static JsonObject PathItem(JsonObject document) => document["paths"]!["/customers/{id}"]!.AsObject();
    private static JsonObject Operation(JsonObject document) => PathItem(document)["post"]!.AsObject();
    private static JsonObject RequestSchema(JsonObject document) =>
        Operation(document)["requestBody"]!["content"]!["application/json"]!["schema"]!.AsObject();
    private static JsonObject ResponseSchema(JsonObject document) =>
        Operation(document)["responses"]!["200"]!["content"]!["application/json"]!["schema"]!.AsObject();

    [Test]
    public void IgnoresDocumentationAndComparesDirectionalSchemas()
    {
        var after = Copy();
        after["info"]!["title"] = "Customer API";
        RequestSchema(after)["properties"]!["name"]!["maxLength"] = 20;
        ResponseSchema(after)["maxLength"] = 20;
        var result = OpenApiDiff.Compare(Document, after.ToJsonString());
        Assert.That(result.Compatibility, Is.EqualTo(SchemaCompatibility.PotentiallyBreaking));
        Assert.That(result.Findings.All(f => f.Path.Contains("/requestBody/")), Is.True);
        Assert.That(result.Structure.Changes, Is.Not.Empty);

        after = Copy();
        ResponseSchema(after)["type"] = new JsonArray("string", "integer");
        result = OpenApiDiff.Compare(Document, after.ToJsonString());
        Assert.That(result.Compatibility, Is.EqualTo(SchemaCompatibility.PotentiallyBreaking));
        Assert.That(result.Findings.Any(f => f.Path.Contains("/responses/200/")), Is.True);

        after = Copy();
        RequestSchema(after)["properties"]!["name"]!["type"] = new JsonArray("string", "null");
        ResponseSchema(after)["maxLength"] = 20;
        Assert.That(OpenApiDiff.Compare(Document, after.ToJsonString()).Compatibility, Is.EqualTo(SchemaCompatibility.Compatible));
    }

    [Test]
    public void DetectsOperationsParametersAndBodyRequirements()
    {
        var after = Copy();
        var operation = Operation(after);
        operation["parameters"]!.AsArray().Add(JsonNode.Parse("""{"in":"query","name":"filter","required":true,"schema":{"type":"string"}}"""));
        operation["requestBody"]!["required"] = true;
        operation["responses"]!["201"] = JsonNode.Parse("""{"description":"Created"}""");
        var result = OpenApiDiff.Compare(Document, after.ToJsonString());
        Assert.That(result.Compatibility, Is.EqualTo(SchemaCompatibility.PotentiallyBreaking));
        Assert.That(result.Findings.Select(f => f.Message), Does.Contain("Required parameter added."));
        Assert.That(result.Findings.Select(f => f.Message), Does.Contain("Request body became required."));
        Assert.That(result.Findings.Select(f => f.Message), Does.Contain("Response status added."));

        PathItem(after).Remove("post");
        Assert.That(OpenApiDiff.Compare(Document, after.ToJsonString()).Findings.Select(f => f.Message),
            Does.Contain("Operation removed."));
    }

    [Test]
    public void OperationParametersOverridePathParameters()
    {
        var before = Copy();
        var after = Copy();
        Operation(before)["parameters"]!.AsArray().Add(JsonNode.Parse("""{"in":"path","name":"id","required":true,"schema":{"type":"integer"}}"""));
        Operation(after)["parameters"]!.AsArray().Add(JsonNode.Parse("""{"in":"path","name":"id","required":true,"schema":{"type":"number"}}"""));
        PathItem(after)["parameters"]![0]!["schema"]!["type"] = "boolean";
        Assert.That(OpenApiDiff.Compare(before.ToJsonString(), after.ToJsonString()).Compatibility,
            Is.EqualTo(SchemaCompatibility.Compatible));
    }

    [TestCase("security")]
    [TestCase("servers")]
    public void ReportsUnsupportedContractFeatures(string field)
    {
        var after = Copy();
        after[field] = new JsonArray();
        Assert.That(OpenApiDiff.Compare(Document, after.ToJsonString()).Compatibility, Is.EqualTo(SchemaCompatibility.Unknown));
    }

    [Test]
    public void ReportsReferencesDialectsAndDirectionalAnnotationsAsUnknown()
    {
        var after = Copy();
        Operation(after)["requestBody"] = JsonNode.Parse("""{"$ref":"#/components/requestBodies/Customer"}""");
        Assert.That(OpenApiDiff.Compare(Document, after.ToJsonString()).Compatibility, Is.EqualTo(SchemaCompatibility.Unknown));
        after = Copy();
        ResponseSchema(after)["$ref"] = "#/components/schemas/Customer";
        Assert.That(OpenApiDiff.Compare(Document, after.ToJsonString()).Compatibility, Is.EqualTo(SchemaCompatibility.Unknown));
        after = Copy();
        RequestSchema(after)["properties"]!["name"]!["readOnly"] = true;
        Assert.That(OpenApiDiff.Compare(Document, after.ToJsonString()).Compatibility, Is.EqualTo(SchemaCompatibility.Unknown));
        after = Copy();
        after["openapi"] = "3.0.3";
        Assert.That(OpenApiDiff.Compare(Document, after.ToJsonString()).Compatibility, Is.EqualTo(SchemaCompatibility.Unknown));
    }

    [Test]
    public void ReportsUnsupportedMediaAndStatusRanges()
    {
        var after = Copy();
        Operation(after)["responses"]!["default"] = JsonNode.Parse("""{"description":"Other"}""");
        Operation(after)["requestBody"]!["content"]!["text/plain"] = new JsonObject();
        var result = OpenApiDiff.Compare(Document, after.ToJsonString());
        Assert.That(result.Compatibility, Is.EqualTo(SchemaCompatibility.Unknown));
        Assert.That(result.Findings.Count(f => f.Compatibility == SchemaCompatibility.Unknown), Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void RejectsInvalidJsonDuplicateKeysAndOversizedInputs()
    {
        Assert.Catch<JsonException>(() => OpenApiDiff.Compare("""{"openapi":"3.1.0","openapi":"3.1.1"}""", Document));
        Assert.Catch<JsonException>(() => OpenApiDiff.Compare("{", Document));
        Assert.Catch<JsonException>(() => OpenApiDiff.Compare(new string(' ', 1_000_001), Document));
    }
}