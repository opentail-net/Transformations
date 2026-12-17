using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Transformations.Diff;

/// <summary>Supported RFC 6902 operations.</summary>
public enum JsonPatchKind
{
    /// <summary>Insert a value.</summary>
    Add,
    /// <summary>Remove an existing value.</summary>
    Remove,
    /// <summary>Replace an existing value.</summary>
    Replace,
    /// <summary>Assert equality with an existing value.</summary>
    Test
}

/// <summary>An RFC 6902 operation. A nullable element distinguishes a missing value from JSON null.</summary>
/// <param name="Kind">The operation.</param>
/// <param name="Path">The JSON Pointer.</param>
/// <param name="Value">The operation value, when required.</param>
public sealed record JsonPatchOperation(JsonPatchKind Kind, string Path, JsonElement? Value = null);

/// <summary>A pair of patches that transform the original snapshot and restore it.</summary>
/// <param name="Forward">The original-to-updated patch.</param>
/// <param name="Reverse">The updated-to-original patch.</param>
public sealed record ReversibleJsonPatch(JsonPatchDocument Forward, JsonPatchDocument Reverse);

/// <summary>An immutable sequence of supported JSON Patch operations.</summary>
public sealed class JsonPatchDocument
{
    internal JsonPatchDocument(IEnumerable<JsonPatchOperation> operations) =>
        Operations = Array.AsReadOnly(operations.ToArray());

    /// <summary>Operations in application order.</summary>
    public IReadOnlyList<JsonPatchOperation> Operations { get; }

    /// <summary>Serializes the operations as an RFC 6902 JSON array.</summary>
    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { MaxDepth = 256 }))
        {
            writer.WriteStartArray();
            foreach (var operation in Operations)
            {
                writer.WriteStartObject();
                writer.WriteString("op", operation.Kind.ToString().ToLowerInvariant());
                writer.WriteString("path", operation.Path);
                if (operation.Value is { } value)
                {
                    writer.WritePropertyName("value");
                    value.WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

/// <summary>Creates and applies reversible JSON patches using add, remove and replace operations.</summary>
public static class JsonPatch
{
    private const int MaxCharacters = 1_000_000;
    private const int MaxOperations = 10_000;
    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = 256 };
    private static readonly JsonSerializerOptions WriteOptions = new() { MaxDepth = 256 };

    /// <summary>Creates forward and reverse patches. Throws if a complete patch exceeds the limits.</summary>
    public static ReversibleJsonPatch Create(string before, string after, int maxOperations = 1000)
    {
        if (maxOperations < 0 || maxOperations > MaxOperations) throw new ArgumentOutOfRangeException(nameof(maxOperations));
        using var left = Parse(before);
        using var right = Parse(after);
        var forward = new List<JsonPatchOperation>();
        var reverse = new List<JsonPatchOperation>();
        int pathCharacters = 0;

        void Emit(JsonPatchKind kind, string path, JsonElement? oldValue, JsonElement? newValue)
        {
            if (forward.Count == maxOperations) throw new InvalidOperationException("Patch operation limit reached.");
            if (path.Length > 4096 || (long)pathCharacters + path.Length > MaxCharacters)
                throw new InvalidOperationException("Patch path limit reached.");
            pathCharacters += path.Length;
            forward.Add(new(kind, path, kind == JsonPatchKind.Remove ? null : newValue?.Clone()));
            var inverse = kind switch
            {
                JsonPatchKind.Add => JsonPatchKind.Remove,
                JsonPatchKind.Remove => JsonPatchKind.Add,
                _ => JsonPatchKind.Replace
            };
            reverse.Add(new(inverse, path, inverse == JsonPatchKind.Remove ? null : oldValue?.Clone()));
        }

        void Walk(JsonElement oldValue, JsonElement newValue, string path)
        {
            if (oldValue.ValueKind != newValue.ValueKind)
            { Emit(JsonPatchKind.Replace, path, oldValue, newValue); return; }
            if (oldValue.ValueKind == JsonValueKind.Object)
            {
                var a = oldValue.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                var b = newValue.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                foreach (string name in a.Keys.Union(b.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
                {
                    string child = path + "/" + JsonDiff.Escape(name);
                    bool hasA = a.TryGetValue(name, out var x);
                    bool hasB = b.TryGetValue(name, out var y);
                    if (!hasA) Emit(JsonPatchKind.Add, child, null, y);
                    else if (!hasB) Emit(JsonPatchKind.Remove, child, x, null);
                    else Walk(x, y, child);
                }
            }
            else if (oldValue.ValueKind == JsonValueKind.Array)
            {
                var a = oldValue.EnumerateArray().ToArray();
                var b = newValue.EnumerateArray().ToArray();
                int shared = Math.Min(a.Length, b.Length);
                string Child(int index) => path + "/" + index.ToString(CultureInfo.InvariantCulture);
                for (int i = 0; i < shared; i++) Walk(a[i], b[i], Child(i));
                for (int i = a.Length - 1; i >= shared; i--) Emit(JsonPatchKind.Remove, Child(i), a[i], null);
                for (int i = shared; i < b.Length; i++) Emit(JsonPatchKind.Add, Child(i), null, b[i]);
            }
            else if (!JsonDiff.ScalarEqual(oldValue, newValue))
                Emit(JsonPatchKind.Replace, path, oldValue, newValue);
        }

        Walk(left.RootElement, right.RootElement, "");
        reverse.Reverse();
        return new(new(forward), new(reverse));
    }

    /// <summary>Parses an RFC 6902 patch using add, remove, replace and test. Other operations are rejected.</summary>
    public static JsonPatchDocument ParseDocument(string json)
    {
        using var document = Parse(json, 16_000_000, 256);
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("A patch must be an array.");
        var operations = new List<JsonPatchOperation>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (operations.Count == MaxOperations) throw new JsonException("Patch operation limit reached.");
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("op", out var op) ||
                op.ValueKind != JsonValueKind.String || !item.TryGetProperty("path", out var path) ||
                path.ValueKind != JsonValueKind.String) throw new JsonException("A patch operation requires op and path.");
            var kind = op.GetString() switch
            {
                "add" => JsonPatchKind.Add, "remove" => JsonPatchKind.Remove,
                "replace" => JsonPatchKind.Replace, "test" => JsonPatchKind.Test,
                _ => throw new JsonException("Unsupported JSON Patch operation.")
            };
            string pointer = path.GetString()!;
            ParsePointer(pointer);
            JsonElement? value = item.TryGetProperty("value", out var v) ? v.Clone() : null;
            if (kind != JsonPatchKind.Remove && value is null) throw new JsonException("Operation requires a value.");
            operations.Add(new(kind, pointer, kind == JsonPatchKind.Remove ? null : value));
        }
        return new(operations);
    }

    /// <summary>Applies a patch to a private copy. Failure leaves the supplied document unchanged.</summary>
    public static string Apply(string document, JsonPatchDocument patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        using var parsed = Parse(document, 8_000_000, 256);
        JsonNode? root = JsonNode.Parse(parsed.RootElement.GetRawText(), documentOptions: ParseOptions);
        foreach (var operation in patch.Operations)
        {
            string[] parts = ParsePointer(operation.Path);
            JsonNode? value = operation.Value is { } v ? JsonNode.Parse(v.GetRawText(), documentOptions: ParseOptions) : null;
            if (parts.Length == 0)
            {
                if (operation.Kind == JsonPatchKind.Remove) throw new InvalidOperationException("Removing the document root is unsupported.");
                if (operation.Kind == JsonPatchKind.Test) { Test(root, operation.Value!.Value); continue; }
                root = value;
                continue;
            }
            JsonNode? parent = root;
            foreach (string part in parts[..^1]) parent = Existing(parent, part);
            string last = parts[^1];
            if (parent is JsonObject obj)
            {
                bool exists = obj.TryGetPropertyValue(last, out var existing);
                if (operation.Kind != JsonPatchKind.Add && !exists) throw Missing();
                switch (operation.Kind)
                {
                    case JsonPatchKind.Add:
                    case JsonPatchKind.Replace: obj[last] = value; break;
                    case JsonPatchKind.Remove: obj.Remove(last); break;
                    case JsonPatchKind.Test: Test(existing, operation.Value!.Value); break;
                }
            }
            else if (parent is JsonArray array)
            {
                int index = Index(last, array.Count, operation.Kind == JsonPatchKind.Add);
                switch (operation.Kind)
                {
                    case JsonPatchKind.Add: array.Insert(index, value); break;
                    case JsonPatchKind.Replace: array[index] = value; break;
                    case JsonPatchKind.Remove: array.RemoveAt(index); break;
                    case JsonPatchKind.Test: Test(array[index], operation.Value!.Value); break;
                }
            }
            else throw Missing();
        }
        string result = root?.ToJsonString(WriteOptions) ?? "null";
        if (result.Length > 8_000_000) throw new JsonException("Patched document exceeds the supported size.");
        using var validation = JsonDocument.Parse(result, new JsonDocumentOptions { MaxDepth = 256 });
        JsonDiff.Validate(validation.RootElement, 0, "");
        return result;
    }

    private static JsonDocument Parse(string json, int maxCharacters = MaxCharacters, int maxDepth = 128)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > maxCharacters) throw new JsonException("JSON exceeds the supported size.");
        var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = maxDepth });
        try { JsonDiff.Validate(document.RootElement, 0, ""); return document; }
        catch { document.Dispose(); throw; }
    }

    private static string[] ParsePointer(string path)
    {
        if (path.Length > 4096) throw new JsonException("JSON Pointer exceeds the supported size.");
        if (path == "") return [];
        if (!path.StartsWith('/')) throw new JsonException("Invalid JSON Pointer.");
        var parts = path[1..].Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            for (int j = 0; j < parts[i].Length; j++)
                if (parts[i][j] == '~' && (++j >= parts[i].Length || parts[i][j] is not ('0' or '1')))
                    throw new JsonException("Invalid JSON Pointer escape.");
            parts[i] = parts[i].Replace("~1", "/").Replace("~0", "~");
        }
        return parts;
    }

    private static JsonNode? Existing(JsonNode? parent, string part)
    {
        if (parent is JsonObject obj && obj.TryGetPropertyValue(part, out var value)) return value;
        if (parent is JsonArray array) return array[Index(part, array.Count, false)];
        throw Missing();
    }

    private static int Index(string part, int count, bool allowEnd)
    {
        if (allowEnd && part == "-") return count;
        if (part.Length == 0 || part.Length > 1 && part[0] == '0' ||
            !part.All(c => c is >= '0' and <= '9') ||
            !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
            index > count || !allowEnd && index == count) throw Missing();
        return index;
    }

    private static void Test(JsonNode? actual, JsonElement expected)
    {
        var element = JsonSerializer.SerializeToElement(actual, WriteOptions);
        if (!JsonDiff.Equal(element, expected)) throw new InvalidOperationException("JSON Patch test failed.");
    }

    private static InvalidOperationException Missing() => new("JSON Patch target does not exist.");
}