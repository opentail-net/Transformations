using System.Globalization;
using System.Text.Json;

namespace Transformations.Diff;

/// <summary>A string property used to identify records in an array at a pointer pattern.</summary>
/// <param name="Path">A JSON Pointer pattern. An entire * segment matches one segment.</param>
/// <param name="Property">The required nonempty string property on each record.</param>
public sealed record JsonArrayKeyRule(string Path, string Property);

/// <summary>Policies for comparing API payload snapshots.</summary>
public sealed record JsonPayloadDiffOptions
{
    /// <summary>Pointer patterns to omit, including their descendants, in either input.</summary>
    public IReadOnlyList<string> IgnorePaths { get; init; } = [];

    /// <summary>Arrays to match by identity. Other arrays are compared by position.</summary>
    public IReadOnlyList<JsonArrayKeyRule> ArrayKeys { get; init; } = [];

    /// <summary>Capture JSON values in the result. Containers are withheld when ignore rules are configured.</summary>
    public bool IncludeValues { get; init; }

    /// <summary>Maximum depth for reported changes, from 0 to 256.</summary>
    public int MaxDepth { get; init; } = 64;

    /// <summary>Maximum number of reported changes.</summary>
    public int MaxChanges { get; init; } = 1000;
}

/// <summary>A payload change with physical pointers in each input.</summary>
/// <param name="Kind">The observed change.</param>
/// <param name="BeforePath">The old pointer, or null for an addition.</param>
/// <param name="AfterPath">The new pointer, or null for a removal.</param>
/// <param name="Before">The old JSON value when captured.</param>
/// <param name="After">The new JSON value when captured.</param>
/// <param name="PossibleShapeChange">A property was added/removed or its JSON type changed. This does not establish API compatibility.</param>
public sealed record JsonPayloadChange(JsonChangeKind Kind, string? BeforePath, string? AfterPath,
    string? Before, string? After, bool PossibleShapeChange);

/// <summary>Results of a policy-based comparison.</summary>
public sealed class JsonPayloadDiffResult
{
    internal JsonPayloadDiffResult(List<JsonPayloadChange> changes, JsonDiffStopReason? stopReason)
    {
        Changes = changes.AsReadOnly();
        StopReason = stopReason;
    }

    /// <summary>Changes in deterministic traversal order.</summary>
    public IReadOnlyList<JsonPayloadChange> Changes { get; }

    /// <summary>Whether the comparison examined all relevant changes.</summary>
    public bool IsComplete => StopReason is null;

    /// <summary>The reason comparison stopped, if any.</summary>
    public JsonDiffStopReason? StopReason { get; }
}

/// <summary>Compares API payloads using explicit exclusions and optional array identities.</summary>
public static class JsonPayloadDiff
{
    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = 256 };

    /// <summary>Compares JSON strings. Invalid input and ambiguous array identities are rejected.</summary>
    public static JsonPayloadDiffResult Compare(string before, string after, JsonPayloadDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        using var a = JsonDocument.Parse(before, ParseOptions);
        using var b = JsonDocument.Parse(after, ParseOptions);
        return Compare(a.RootElement, b.RootElement, options);
    }

    /// <summary>Compares JSON elements while their owning documents are alive.</summary>
    public static JsonPayloadDiffResult Compare(JsonElement before, JsonElement after, JsonPayloadDiffOptions? options = null)
    {
        options ??= new();
        if (options.MaxDepth is < 0 or > 256 || options.MaxChanges < 0)
            throw new ArgumentOutOfRangeException(nameof(options));
        ArgumentNullException.ThrowIfNull(options.IgnorePaths);
        ArgumentNullException.ThrowIfNull(options.ArrayKeys);
        var ignores = options.IgnorePaths.Select(ParsePattern).ToArray();
        var rules = options.ArrayKeys.Select(rule =>
        {
            ArgumentNullException.ThrowIfNull(rule);
            if (string.IsNullOrEmpty(rule.Property)) throw new ArgumentException("Array key property must be nonempty.", nameof(options));
            return (Pattern: ParsePattern(rule.Path), rule.Property);
        }).ToArray();
        for (int i = 0; i < rules.Length; i++)
            for (int j = i + 1; j < rules.Length; j++)
                if (Overlap(rules[i].Pattern, rules[j].Pattern))
                    throw new ArgumentException("Array key patterns overlap.", nameof(options));

        JsonDiff.Validate(before, 0, "");
        JsonDiff.Validate(after, 0, "");
        var state = new Comparison(options, ignores, rules);
        state.Walk(before, after, "", "", "", 0, false);
        return new JsonPayloadDiffResult(state.Changes, state.StopReason);
    }

    private static string[] ParsePattern(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path == "") return [];
        if (!path.StartsWith('/')) throw new ArgumentException("A pointer pattern must be empty or start with '/'.", nameof(path));
        string[] parts = path[1..].Split('/');
        foreach (string part in parts)
            for (int i = 0; i < part.Length; i++)
                if (part[i] == '~' && (++i >= part.Length || part[i] is not ('0' or '1')))
                    throw new ArgumentException("Invalid JSON Pointer escape.", nameof(path));
        return parts;
    }

    private static bool Overlap(string[] a, string[] b) =>
        a.Length == b.Length && a.Zip(b).All(pair => pair.First == "*" || pair.Second == "*" || pair.First == pair.Second);

    private static bool Matches(string[] pattern, string path)
    {
        string[] parts = path.Length == 0 ? [] : path[1..].Split('/');
        return pattern.Length == parts.Length && pattern.Zip(parts).All(p => p.First == "*" || p.First == p.Second);
    }

    private sealed class Comparison(JsonPayloadDiffOptions options, string[][] ignores, (string[] Pattern, string Property)[] rules)
    {
        internal List<JsonPayloadChange> Changes { get; } = [];
        internal JsonDiffStopReason? StopReason { get; private set; }

        internal void Walk(JsonElement? a, JsonElement? b, string? oldPath, string? newPath, string policyPath, int depth, bool property)
        {
            if (StopReason is not null || IsIgnored(oldPath) || IsIgnored(newPath)) return;
            if (depth > options.MaxDepth) { StopReason = JsonDiffStopReason.MaxDepth; return; }
            if (!a.HasValue)
            {
                ValidateSubtree(b!.Value, null, newPath, policyPath);
                Add(JsonChangeKind.Added, null, b, null, newPath, property);
                return;
            }
            if (!b.HasValue)
            {
                ValidateSubtree(a.Value, oldPath, null, policyPath);
                Add(JsonChangeKind.Removed, a, null, oldPath, null, property);
                return;
            }
            var x = a.Value;
            var y = b.Value;
            if (x.ValueKind != y.ValueKind)
            {
                ValidateSubtree(x, oldPath, null, policyPath);
                ValidateSubtree(y, null, newPath, policyPath);
                bool sameBoolean = (x.ValueKind is JsonValueKind.True or JsonValueKind.False) &&
                                   (y.ValueKind is JsonValueKind.True or JsonValueKind.False);
                Add(JsonChangeKind.Changed, x, y, oldPath, newPath, !sameBoolean);
                return;
            }
            if (x.ValueKind is JsonValueKind.Object or JsonValueKind.Array && depth == options.MaxDepth)
            {
                if (!JsonDiff.Equal(x, y)) StopReason = JsonDiffStopReason.MaxDepth;
                else ValidateSubtree(x, oldPath, newPath, policyPath);
                return;
            }
            if (x.ValueKind == JsonValueKind.Object)
            {
                var left = x.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                var right = y.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                foreach (string name in left.Keys.Union(right.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
                {
                    bool hasA = left.TryGetValue(name, out var v1), hasB = right.TryGetValue(name, out var v2);
                    string suffix = "/" + JsonDiff.Escape(name);
                    Walk(hasA ? v1 : null, hasB ? v2 : null, hasA ? oldPath + suffix : null,
                        hasB ? newPath + suffix : null, policyPath + suffix, depth + 1, true);
                    if (StopReason is not null) break;
                }
            }
            else if (x.ValueKind == JsonValueKind.Array)
            {
                var rule = rules.FirstOrDefault(r => Matches(r.Pattern, policyPath));
                if (rule.Property is not null)
                {
                    var left = Index(x, rule.Property, oldPath!);
                    var right = Index(y, rule.Property, newPath!);
                    foreach (string key in left.Keys.Union(right.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
                    {
                        bool hasA = left.TryGetValue(key, out var v1), hasB = right.TryGetValue(key, out var v2);
                        string oldSuffix = "/" + v1.Index.ToString(CultureInfo.InvariantCulture);
                        string newSuffix = "/" + v2.Index.ToString(CultureInfo.InvariantCulture);
                        Walk(hasA ? v1.Value : null, hasB ? v2.Value : null,
                            hasA ? oldPath + oldSuffix : null, hasB ? newPath + newSuffix : null,
                            policyPath + (hasB ? newSuffix : oldSuffix), depth + 1, false);
                        if (StopReason is not null) break;
                    }
                }
                else
                {
                    var left = x.EnumerateArray().ToArray();
                    var right = y.EnumerateArray().ToArray();
                    for (int i = 0; i < Math.Max(left.Length, right.Length); i++)
                    {
                        string suffix = "/" + i.ToString(CultureInfo.InvariantCulture);
                        Walk(i < left.Length ? left[i] : null, i < right.Length ? right[i] : null,
                            i < left.Length ? oldPath + suffix : null, i < right.Length ? newPath + suffix : null,
                            policyPath + suffix, depth + 1, false);
                        if (StopReason is not null) break;
                    }
                }
            }
            else if (!JsonDiff.ScalarEqual(x, y)) Add(JsonChangeKind.Changed, x, y, oldPath, newPath, false);
        }

        private bool IsIgnored(string? path) => path is not null && ignores.Any(p => Matches(p, path));

        // Added, removed or replaced containers are reported once, but their keyed arrays still need validation.
        private void ValidateSubtree(JsonElement value, string? oldPath, string? newPath, string policyPath)
        {
            if (rules.Length == 0 || IsIgnored(oldPath) || IsIgnored(newPath)) return;
            if (value.ValueKind == JsonValueKind.Array)
            {
                var rule = rules.FirstOrDefault(r => Matches(r.Pattern, policyPath));
                if (rule.Property is not null) Index(value, rule.Property, (newPath ?? oldPath)!);
                int i = 0;
                foreach (var item in value.EnumerateArray())
                {
                    string suffix = "/" + (i++).ToString(CultureInfo.InvariantCulture);
                    ValidateSubtree(item, oldPath is null ? null : oldPath + suffix,
                        newPath is null ? null : newPath + suffix, policyPath + suffix);
                }
            }
            else if (value.ValueKind == JsonValueKind.Object)
            {
                foreach (var member in value.EnumerateObject())
                {
                    string suffix = "/" + JsonDiff.Escape(member.Name);
                    ValidateSubtree(member.Value, oldPath is null ? null : oldPath + suffix,
                        newPath is null ? null : newPath + suffix, policyPath + suffix);
                }
            }
        }

        private static Dictionary<string, (JsonElement Value, int Index)> Index(JsonElement array, string property, string path)
        {
            var result = new Dictionary<string, (JsonElement, int)>(StringComparer.Ordinal);
            int index = 0;
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty(property, out var key) ||
                    key.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(key.GetString()))
                    throw new InvalidOperationException("Missing or non-string array identity at " + path + ".");
                if (!result.TryAdd(key.GetString()!, (item, index++)))
                    throw new InvalidOperationException("Duplicate array identity at " + path + ".");
            }
            return result;
        }

        private string? Capture(JsonElement? value)
        {
            if (!options.IncludeValues || !value.HasValue) return null;
            // An added or replaced container can contain ignored descendants.
            if (ignores.Length > 0 && value.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) return null;
            return JsonDiff.SerializeValue(value.Value);
        }
        private void Add(JsonChangeKind kind, JsonElement? a, JsonElement? b, string? oldPath, string? newPath, bool shape)
        {
            if (Changes.Count >= options.MaxChanges) { StopReason = JsonDiffStopReason.MaxChanges; return; }
            Changes.Add(new(kind, oldPath, newPath,
                Capture(a),
                Capture(b), shape));
        }
    }
}
