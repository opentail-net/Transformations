using System.Text.Json;
using Transformations.Diff.Schema;

namespace Transformations.Diff.OpenApi;

/// <summary>Compares supported inline OpenAPI 3.1 JSON contracts.</summary>
public static class OpenApiDiff
{
    private const int MaxInputCharacters = 1_000_000;

    /// <summary>
    /// Compare paths, operations, inline parameters and JSON request/response schemas.
    /// Unsupported contract features produce an unknown assessment. References are never fetched.
    /// </summary>
    public static OpenApiDiffResult Compare(string before, string after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (before.Length > MaxInputCharacters || after.Length > MaxInputCharacters)
            throw new JsonException("OpenAPI document exceeds the supported size.");

        var parse = new JsonDocumentOptions { MaxDepth = 128 };
        using var left = JsonDocument.Parse(before, parse);
        using var right = JsonDocument.Parse(after, parse);
        // Also rejects duplicate properties throughout both documents.
        var structure = JsonDiff.Compare(left.RootElement, right.RootElement);
        var findings = new List<OpenApiFinding>();
        var comparison = new Comparison(findings);
        if (!structure.IsComplete)
            comparison.Unknown("", "Structural comparison reached its limit.");
        var oldContract = comparison.Read(left.RootElement, "Before");
        var newContract = comparison.Read(right.RootElement, "After");
        comparison.Compare(oldContract, newContract);
        return new(structure, findings);
    }

    private static string Escape(string value) => value.Replace("~", "~0").Replace("/", "~1");

    private sealed record Parameter(bool Required, string Schema, string Path);
    private sealed record Body(bool Required, Dictionary<string, string> Content);
    private sealed record Operation(Dictionary<(string Location, string Name), Parameter> Parameters,
        Body? Request, Dictionary<string, Dictionary<string, string>> Responses);
    private sealed record Contract(Dictionary<(string Path, string Method), Operation> Operations);

    private sealed class Comparison(List<OpenApiFinding> findings)
    {
        private static readonly HashSet<string> Methods = new(StringComparer.Ordinal)
            { "get", "put", "post", "delete", "options", "head", "patch", "trace" };
        private string _side = "";

        private void Add(string path, SchemaCompatibility compatibility, string message)
        {
            if (findings.Count < 999) findings.Add(new(path, compatibility, message));
            else if (findings.Count == 999)
                findings.Add(new("", SchemaCompatibility.Unknown, "Finding limit reached."));
        }

        internal void Unknown(string path, string message) =>
            Add(path, SchemaCompatibility.Unknown, (_side.Length == 0 ? "" : _side + ": ") + message);

        private void Risk(string path, string message) =>
            Add(path, SchemaCompatibility.PotentiallyBreaking, message);

        internal Contract Read(JsonElement root, string side)
        {
            _side = side;
            Object(root, "");
            Check(root, "", ["openapi", "info", "paths", "components", "tags", "externalDocs", "jsonSchemaDialect"]);
            string version = String(root, "openapi", "");
            if (!Version.TryParse(version, out var parsed) || parsed.Major != 3 || parsed.Minor != 1)
                { Unknown("/openapi", "Only OpenAPI 3.1 documents are supported."); return new(new()); }
            if (root.TryGetProperty("jsonSchemaDialect", out var dialect) &&
                (dialect.ValueKind != JsonValueKind.String || dialect.GetString() is not
                ("https://spec.openapis.org/oas/3.1/dialect/base" or "https://json-schema.org/draft/2020-12/schema")))
                Unknown("/jsonSchemaDialect", "Unsupported schema dialect.");

            var operations = new Dictionary<(string, string), Operation>();
            if (!root.TryGetProperty("paths", out var paths))
            {
                Unknown("/paths", "A paths object is required for this comparison.");
                return new(operations);
            }
            Object(paths, "/paths");
            foreach (var path in paths.EnumerateObject())
            {
                string at = "/paths/" + Escape(path.Name);
                if (!path.Name.StartsWith('/')) { Unknown(at, "Unsupported path entry."); continue; }
                Object(path.Value, at);
                Check(path.Value, at, ["summary", "description", "parameters", .. Methods]);
                var shared = ReadParameters(path.Value, at);
                foreach (var method in path.Value.EnumerateObject().Where(p => Methods.Contains(p.Name)))
                {
                    if (operations.Count == 512) throw new JsonException("Too many OpenAPI operations.");
                    string opPath = at + "/" + method.Name;
                    Object(method.Value, opPath);
                    Check(method.Value, opPath, ["summary", "description", "operationId", "tags",
                        "deprecated", "externalDocs", "parameters", "requestBody", "responses"]);
                    var parameters = new Dictionary<(string, string), Parameter>(shared);
                    foreach (var pair in ReadParameters(method.Value, opPath)) parameters[pair.Key] = pair.Value;
                    Body? body = method.Value.TryGetProperty("requestBody", out var bodyValue)
                        ? ReadBody(bodyValue, opPath + "/requestBody") : null;
                    var responses = ReadResponses(method.Value, opPath);
                    operations.Add((path.Name, method.Name), new(parameters, body, responses));
                }
            }
            return new(operations);
        }

        private Dictionary<(string, string), Parameter> ReadParameters(JsonElement parent, string at)
        {
            var result = new Dictionary<(string, string), Parameter>();
            if (!parent.TryGetProperty("parameters", out var parameters)) return result;
            if (parameters.ValueKind != JsonValueKind.Array) throw Invalid(at + "/parameters");
            int index = 0;
            foreach (var parameter in parameters.EnumerateArray())
            {
                string path = at + "/parameters/" + index++;
                Object(parameter, path);
                if (parameter.TryGetProperty("$ref", out _)) { Unknown(path, "Parameter references are unsupported."); continue; }
                Check(parameter, path, ["name", "in", "required", "schema", "description", "deprecated"]);
                string name = String(parameter, "name", path);
                string location = String(parameter, "in", path);
                if (location is not ("path" or "query" or "header" or "cookie")) throw Invalid(path + "/in");
                bool required = Boolean(parameter, "required", path);
                if (location == "path" && !required) throw Invalid(path + "/required");
                if (location == "header") name = name.ToLowerInvariant();
                if (!parameter.TryGetProperty("schema", out _)) Unknown(path, "Parameter schema is required for comparison.");
                if (!result.TryAdd((location, name), new(required, ReadSchema(parameter, path), path)))
                    throw new JsonException("Duplicate parameter at " + path);
            }
            return result;
        }

        private Body ReadBody(JsonElement body, string path)
        {
            Object(body, path);
            if (body.TryGetProperty("$ref", out _))
            { Unknown(path, "Request body references are unsupported."); return new(false, new()); }
            Check(body, path, ["description", "required", "content"]);
            return new(Boolean(body, "required", path), ReadContent(body, path, required: true));
        }

        private Dictionary<string, Dictionary<string, string>> ReadResponses(JsonElement op, string at)
        {
            if (!op.TryGetProperty("responses", out var responses)) throw Invalid(at + "/responses");
            Object(responses, at + "/responses");
            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            foreach (var response in responses.EnumerateObject())
            {
                string path = at + "/responses/" + Escape(response.Name);
                if (response.Name.Length != 3 || response.Name[0] is < '1' or > '5' ||
                    response.Name[1] is < '0' or > '9' || response.Name[2] is < '0' or > '9')
                { Unknown(path, "Only explicit numeric response statuses are supported."); continue; }
                Object(response.Value, path);
                Check(response.Value, path, ["description", "content"]);
                result.Add(response.Name, ReadContent(response.Value, path, required: false));
            }
            return result;
        }

        private Dictionary<string, string> ReadContent(JsonElement parent, string at, bool required)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!parent.TryGetProperty("content", out var content))
            {
                if (required) throw Invalid(at + "/content");
                return result;
            }
            Object(content, at + "/content");
            foreach (var media in content.EnumerateObject())
            {
                string path = at + "/content/" + Escape(media.Name);
                if (!string.Equals(media.Name, "application/json", StringComparison.OrdinalIgnoreCase))
                { Unknown(path, "Only application/json content is supported."); continue; }
                Object(media.Value, path);
                Check(media.Value, path, ["schema", "example", "examples"]);
                if (!result.TryAdd("application/json", ReadSchema(media.Value, path)))
                    throw new JsonException("Duplicate media type at " + path);
            }
            return result;
        }

        private string ReadSchema(JsonElement parent, string at)
        {
            if (!parent.TryGetProperty("schema", out var schema)) return "true";
            if (ContainsDirectionalAnnotation(schema))
                Unknown(at + "/schema", "readOnly and writeOnly schema annotations require directional handling.");
            return schema.GetRawText();
        }

        private static bool ContainsDirectionalAnnotation(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object)
                return value.EnumerateObject().Any(p =>
                    (p.Name is "readOnly" or "writeOnly" && p.Value.ValueKind == JsonValueKind.True) ||
                    ContainsDirectionalAnnotation(p.Value));
            return value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(ContainsDirectionalAnnotation);
        }

        internal void Compare(Contract before, Contract after)
        {
            _side = "";
            foreach (var (key, oldOp) in before.Operations.OrderBy(p => p.Key.Path, StringComparer.Ordinal)
                .ThenBy(p => p.Key.Method, StringComparer.Ordinal))
            {
                string at = "/paths/" + Escape(key.Path) + "/" + key.Method;
                if (!after.Operations.TryGetValue(key, out var newOp))
                { Risk(at, "Operation removed."); continue; }
                foreach (var (parameter, oldValue) in oldOp.Parameters)
                {
                    if (!newOp.Parameters.TryGetValue(parameter, out var newValue))
                    { Risk(oldValue.Path, "Parameter removed."); continue; }
                    if (!oldValue.Required && newValue.Required) Risk(newValue.Path, "Parameter became required.");
                    CompareSchema(oldValue.Schema, newValue.Schema, newValue.Path + "/schema",
                        SchemaCompatibilityDirection.Requests);
                }
                foreach (var (parameter, value) in newOp.Parameters)
                    if (!oldOp.Parameters.ContainsKey(parameter) && value.Required)
                        Risk(value.Path, "Required parameter added.");

                if (oldOp.Request is { } oldBody && newOp.Request is { } newBody)
                {
                    if (!oldBody.Required && newBody.Required) Risk(at + "/requestBody", "Request body became required.");
                    CompareContent(oldBody.Content, newBody.Content, at + "/requestBody", SchemaCompatibilityDirection.Requests);
                }
                else if (oldOp.Request is not null) Risk(at + "/requestBody", "Request body removed.");
                else if (newOp.Request?.Required == true) Risk(at + "/requestBody", "Required request body added.");

                foreach (var (status, oldContent) in oldOp.Responses)
                {
                    string path = at + "/responses/" + status;
                    if (!newOp.Responses.TryGetValue(status, out var newContent))
                    { Risk(path, "Response status removed."); continue; }
                    CompareContent(oldContent, newContent, path, SchemaCompatibilityDirection.Responses);
                }
                foreach (string status in newOp.Responses.Keys)
                    if (!oldOp.Responses.ContainsKey(status)) Risk(at + "/responses/" + status, "Response status added.");
            }
        }

        private void CompareContent(Dictionary<string, string> before, Dictionary<string, string> after,
            string at, SchemaCompatibilityDirection direction)
        {
            foreach (var (media, schema) in before)
            {
                string path = at + "/content/" + Escape(media);
                if (!after.TryGetValue(media, out var other))
                { Risk(path, "Media type removed."); continue; }
                CompareSchema(schema, other, path + "/schema", direction);
            }
            if (direction == SchemaCompatibilityDirection.Responses)
                foreach (string media in after.Keys)
                    if (!before.ContainsKey(media)) Risk(at + "/content/" + Escape(media), "Response media type added.");
        }

        private void CompareSchema(string before, string after, string at, SchemaCompatibilityDirection direction)
        {
            var result = JsonSchemaDiff.Compare(before, after, new() { Direction = direction });
            if (result.Compatibility == SchemaCompatibility.Compatible) return;
            foreach (var finding in result.Findings)
                Add(at + finding.Path, result.Compatibility, finding.Message);
        }

        private void Check(JsonElement value, string path, string[] allowed)
        {
            foreach (var property in value.EnumerateObject())
                if (!allowed.Contains(property.Name, StringComparer.Ordinal))
                    Unknown(path + "/" + Escape(property.Name), "Unsupported contract field.");
        }

        private static void Object(JsonElement value, string path)
        {
            if (value.ValueKind != JsonValueKind.Object) throw Invalid(path);
        }

        private static string String(JsonElement value, string name, string path)
        {
            if (!value.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String ||
                string.IsNullOrEmpty(property.GetString())) throw Invalid(path + "/" + name);
            return property.GetString()!;
        }

        private static bool Boolean(JsonElement value, string name, string path)
        {
            if (!value.TryGetProperty(name, out var property)) return false;
            if (property.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw Invalid(path + "/" + name);
            return property.GetBoolean();
        }

        private static JsonException Invalid(string path) => new("Invalid OpenAPI value at " + path);
    }
}