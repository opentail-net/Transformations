using System.Globalization;
using System.Text.Json;
using Transformations.Diff;

namespace Transformations.Diff.Schema;

[Flags]
internal enum InstanceTypes
{
    None = 0, Null = 1, Boolean = 2, Object = 4, Array = 8, String = 16,
    Integer = 32, Fraction = 64, Number = Integer | Fraction,
    All = Null | Boolean | Object | Array | String | Number
}

internal readonly record struct Scalar(JsonValueKind Kind, string? Text = null, decimal Number = 0)
{
    internal InstanceTypes Type => Kind switch
    {
        JsonValueKind.Null => InstanceTypes.Null,
        JsonValueKind.True or JsonValueKind.False => InstanceTypes.Boolean,
        JsonValueKind.String => InstanceTypes.String,
        JsonValueKind.Number => decimal.Truncate(Number) == Number ? InstanceTypes.Integer : InstanceTypes.Fraction,
        _ => InstanceTypes.None
    };
}

internal sealed class SchemaNode
{
    internal InstanceTypes Types { get; set; } = InstanceTypes.All;
    internal HashSet<Scalar>? Values { get; set; }
    internal string ValuesKeyword { get; set; } = "enum";
    internal Dictionary<string, SchemaNode> Properties { get; } = new(StringComparer.Ordinal);
    internal HashSet<string> Required { get; } = new(StringComparer.Ordinal);
    internal bool AdditionalProperties { get; set; } = true;
    internal SchemaNode? Items { get; set; }
    internal decimal? Minimum { get; set; }
    internal decimal? Maximum { get; set; }
    internal int? MinLength { get; set; }
    internal int? MaxLength { get; set; }
    internal int? MinItems { get; set; }
    internal int? MaxItems { get; set; }

    internal InstanceTypes EffectiveTypes => Values is null
        ? Types
        : Types & Values.Aggregate(InstanceTypes.None, (types, value) => types | value.Type);
}

internal sealed class SchemaReader(List<SchemaFinding> unsupported)
{
    private int _nodes;
    private JsonElement _root;
    private bool _hasIdentifiers;
    private readonly HashSet<string> _resolving = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Annotations = new(StringComparer.Ordinal)
    {
        "title", "description", "default", "examples", "deprecated", "readOnly", "writeOnly", "$comment"
    };

    internal static string Escape(string value) => value.Replace("~", "~0").Replace("/", "~1");

    internal SchemaNode Read(JsonElement element, string path = "", int depth = 0)
    {
        if (depth == 0)
        {
            _root = element;
            _hasIdentifiers = ContainsIdentifier(element);
        }
        if (depth > 64 || ++_nodes > 4096) throw new JsonException("Schema exceeds the supported size or depth.");
        if (element.ValueKind == JsonValueKind.True) return new();
        if (element.ValueKind == JsonValueKind.False) return new() { Types = InstanceTypes.None };
        if (element.ValueKind != JsonValueKind.Object) throw Invalid(path, "A schema must be an object or boolean.");

        if (element.TryGetProperty("$ref", out var reference))
            return ReadReference(element, reference, path, depth);

        var node = new SchemaNode();
        HashSet<Scalar>? values = null;
        Scalar? constant = null;
        foreach (var keyword in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            string at = path + "/" + Escape(keyword.Name);
            var value = keyword.Value;
            switch (keyword.Name)
            {
                case "$defs":
                    if (value.ValueKind != JsonValueKind.Object) throw Invalid(at, "Expected an object of definitions.");
                    break;
                case "$schema":
                    if (value.ValueKind != JsonValueKind.String) throw Invalid(at, "Expected a dialect URI.");
                    if (value.GetString() is not ("https://json-schema.org/draft/2020-12/schema" or "https://json-schema.org/draft/2020-12/schema#"))
                        Unknown(at, "Only JSON Schema 2020-12 is supported.");
                    break;
                case "type":
                    node.Types = ReadTypes(value, at);
                    break;
                case "properties":
                    if (value.ValueKind != JsonValueKind.Object) throw Invalid(at, "Expected an object of schemas.");
                    foreach (var property in value.EnumerateObject())
                        node.Properties.Add(property.Name, Read(property.Value, at + "/" + Escape(property.Name), depth + 1));
                    break;
                case "required":
                    if (value.ValueKind != JsonValueKind.Array) throw Invalid(at, "Expected an array of names.");
                    foreach (var name in value.EnumerateArray())
                        if (name.ValueKind != JsonValueKind.String || !node.Required.Add(name.GetString()!))
                            throw Invalid(at, "Required names must be unique strings.");
                    break;
                case "additionalProperties":
                    if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        node.AdditionalProperties = value.GetBoolean();
                    else if (value.ValueKind == JsonValueKind.Object)
                        Unknown(at, "Schema-valued additionalProperties is not supported.");
                    else throw Invalid(at, "Expected a boolean or schema.");
                    break;
                case "items":
                    node.Items = Read(value, at, depth + 1);
                    break;
                case "enum":
                    if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0 || value.GetArrayLength() > 256)
                        throw Invalid(at, "Expected an array of 1 to 256 values.");
                    values = [];
                    foreach (var item in value.EnumerateArray())
                    {
                        var scalar = ReadScalar(item, at);
                        if (scalar is not null && !values.Add(scalar.Value)) throw Invalid(at, "Enum values must be unique.");
                    }
                    break;
                case "const":
                    constant = ReadScalar(value, at);
                    break;
                case "minimum":
                    node.Minimum = ReadNumber(value, at);
                    break;
                case "maximum":
                    node.Maximum = ReadNumber(value, at);
                    break;
                case "minLength":
                    node.MinLength = ReadCount(value, at);
                    break;
                case "maxLength":
                    node.MaxLength = ReadCount(value, at);
                    break;
                case "minItems":
                    node.MinItems = ReadCount(value, at);
                    break;
                case "maxItems":
                    node.MaxItems = ReadCount(value, at);
                    break;
                default:
                    if (!Annotations.Contains(keyword.Name)) Unknown(at, "Unsupported keyword '" + keyword.Name + "'.");
                    break;
            }
        }
        if (constant is not null)
        {
            node.ValuesKeyword = "const";
            if (values is null) values = [constant.Value];
            else values.IntersectWith([constant.Value]);
        }
        node.Values = values;
        return node;
    }

    private SchemaNode ReadReference(JsonElement schema, JsonElement reference, string path, int depth)
    {
        string at = path + "/$ref";
        if (reference.ValueKind != JsonValueKind.String) throw Invalid(at, "Expected a reference string.");
        foreach (var property in schema.EnumerateObject())
        {
            if (property.Name is "$ref" or "$defs" || Annotations.Contains(property.Name)) continue;
            if (property.Name == "$schema")
            {
                if (property.Value.ValueKind != JsonValueKind.String ||
                    property.Value.GetString() is not ("https://json-schema.org/draft/2020-12/schema" or "https://json-schema.org/draft/2020-12/schema#"))
                    Unknown(path + "/$schema", "Only JSON Schema 2020-12 is supported.");
                continue;
            }
            Unknown(at, "References with validation siblings are not supported.");
            return new();
        }
        string uri = reference.GetString()!;
        if (_hasIdentifiers || !TryLocalPointer(uri, out var parts))
        {
            Unknown(at, "Only local JSON Pointer references without resource identifiers are supported.");
            return new();
        }
        string identity = "#" + string.Concat(parts.Select(p => "/" + Escape(p)));
        if (!_resolving.Add(identity))
        {
            Unknown(at, "Recursive references are not supported.");
            return new();
        }
        try
        {
            var target = _root;
            foreach (string part in parts)
            {
                if (target.ValueKind == JsonValueKind.Object && target.TryGetProperty(part, out var child))
                    target = child;
                else if (target.ValueKind == JsonValueKind.Array &&
                    (part == "0" || part.Length > 0 && part[0] != '0' && part.All(char.IsAsciiDigit)) &&
                    int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int index) &&
                    index >= 0 && index < target.GetArrayLength())
                    target = target[index];
                else
                {
                    Unknown(at, "Local reference target was not found.");
                    return new();
                }
            }
            return Read(target, path, depth + 1);
        }
        finally { _resolving.Remove(identity); }
    }

    private static bool TryLocalPointer(string uri, out string[] parts)
    {
        parts = [];
        if (!uri.StartsWith('#')) return false;
        for (int i = 0; i < uri.Length; i++)
            if (uri[i] == '%' && (i + 2 >= uri.Length || !Uri.IsHexDigit(uri[i + 1]) || !Uri.IsHexDigit(uri[i + 2])))
                return false;
        string fragment;
        try { fragment = Uri.UnescapeDataString(uri[1..]); }
        catch (UriFormatException) { return false; }
        if (fragment.Length == 0) return true;
        if (fragment[0] != '/') return false;
        parts = fragment[1..].Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            for (int j = 0; j < parts[i].Length; j++)
                if (parts[i][j] == '~' && (++j >= parts[i].Length || parts[i][j] is not ('0' or '1')))
                    return false;
            parts[i] = parts[i].Replace("~1", "/").Replace("~0", "~");
        }
        return true;
    }

    private static bool ContainsIdentifier(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
            return value.EnumerateObject().Any(p => p.Name == "$id" || ContainsIdentifier(p.Value));
        return value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(ContainsIdentifier);
    }

    private InstanceTypes ReadTypes(JsonElement value, string path)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        InstanceTypes Parse(JsonElement item)
        {
            if (item.ValueKind != JsonValueKind.String || !names.Add(item.GetString()!))
                throw Invalid(path, "Types must be unique strings.");
            return item.GetString() switch
            {
                "null" => InstanceTypes.Null,
                "boolean" => InstanceTypes.Boolean,
                "object" => InstanceTypes.Object,
                "array" => InstanceTypes.Array,
                "string" => InstanceTypes.String,
                "integer" => InstanceTypes.Integer,
                "number" => InstanceTypes.Number,
                _ => throw Invalid(path, "Unknown JSON Schema type.")
            };
        }
        if (value.ValueKind != JsonValueKind.Array) return Parse(value);
        if (value.GetArrayLength() == 0) throw Invalid(path, "Type array cannot be empty.");
        var result = InstanceTypes.None;
        foreach (var item in value.EnumerateArray()) result |= Parse(item);
        return result;
    }

    private Scalar? ReadScalar(JsonElement value, string path)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => new Scalar(JsonValueKind.String, value.GetString()),
            JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False => new Scalar(value.ValueKind),
            JsonValueKind.Number => ReadNumber(value, path) is decimal number ? new Scalar(JsonValueKind.Number, Number: number) : null,
            _ => UnsupportedScalar(path)
        };
    }

    private Scalar? UnsupportedScalar(string path)
    {
        Unknown(path, "Only scalar enum and const values are supported.");
        return null;
    }

    private decimal? ReadNumber(JsonElement value, string path)
    {
        if (value.ValueKind != JsonValueKind.Number) throw Invalid(path, "Expected a number.");
        if (value.TryGetDecimal(out decimal number))
        {
            var comparison = JsonDiff.Compare(value.GetRawText(), number.ToString("G29", CultureInfo.InvariantCulture));
            if (comparison.IsComplete && comparison.Changes.Count == 0) return number;
        }
        Unknown(path, "Number cannot be represented exactly as a decimal.");
        return null;
    }

    private int? ReadCount(JsonElement value, string path)
    {
        decimal? number = ReadNumber(value, path);
        if (number is null) return null;
        if (number < 0 || decimal.Truncate(number.Value) != number) throw Invalid(path, "Expected a nonnegative integer.");
        if (number > int.MaxValue)
        {
            Unknown(path, "Count exceeds the supported integer range.");
            return null;
        }
        return (int)number.Value;
    }

    private void Unknown(string path, string message)
    {
        if (unsupported.Count < 100) unsupported.Add(new(path, message));
    }

    private static JsonException Invalid(string path, string message) => new(message + " At " + (path == "" ? "the root." : path + "."));
}
