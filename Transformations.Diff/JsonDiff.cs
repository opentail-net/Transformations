using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace Transformations.Diff;

/// <summary>Compares JSON snapshots and reports changes using JSON Pointers.</summary>
public static class JsonDiff
{
    private const int InputDepthLimit = 256;
    private const int NumberLengthLimit = 4096;
    internal static string SerializeValue(JsonElement value) => JsonSerializer.Serialize(value, ValueOptions);
    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = InputDepthLimit };
    private static readonly JsonSerializerOptions ValueOptions = new() { MaxDepth = InputDepthLimit };

    /// <summary>Compares two JSON strings. Invalid JSON and duplicate properties are rejected.</summary>
    /// <exception cref="JsonException">An input is invalid, ambiguous, or exceeds input limits.</exception>
    public static JsonDiffResult Compare(string before, string after, JsonDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        using var left = JsonDocument.Parse(before, ParseOptions);
        using var right = JsonDocument.Parse(after, ParseOptions);
        return Compare(left.RootElement, right.RootElement, options);
    }

    /// <summary>Compares two JSON elements while their owning documents are alive.</summary>
    /// <exception cref="JsonException">An input is ambiguous or exceeds input limits.</exception>
    public static JsonDiffResult Compare(JsonElement before, JsonElement after, JsonDiffOptions? options = null)
    {
        options ??= new JsonDiffOptions();
        if (options.MaxDepth is < 0 or > InputDepthLimit)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxDepth must be between 0 and 256.");
        if (options.MaxChanges < 0)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxChanges must be non-negative.");

        Validate(before, 0, "");
        Validate(after, 0, "");
        var state = new Comparison(options);
        state.Walk(before, after, "", 0);
        return new JsonDiffResult(state.Changes, state.StopReason);
    }

    internal static string Escape(string name) => name.Replace("~", "~0").Replace("/", "~1");

    internal static void Validate(JsonElement value, int depth, string path)
    {
        if (depth > InputDepthLimit)
            throw new JsonException("JSON exceeds the supported input depth.");
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in value.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                        throw new JsonException("Duplicate JSON property at " + path + "/" + Escape(property.Name));
                    Validate(property.Value, depth + 1, path + "/" + Escape(property.Name));
                }
                break;
            case JsonValueKind.Array:
                int index = 0;
                foreach (var item in value.EnumerateArray())
                    Validate(item, depth + 1, path + "/" + (index++).ToString(CultureInfo.InvariantCulture));
                break;
            case JsonValueKind.Number:
                if (value.GetRawText().Length > NumberLengthLimit)
                    throw new JsonException("JSON number exceeds the supported length at " + path);
                break;
            case JsonValueKind.Undefined:
                throw new JsonException("Undefined JSON value at " + path);
        }
    }

    internal static bool ScalarEqual(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind) return false;
        return left.ValueKind switch
        {
            JsonValueKind.String => string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal),
            JsonValueKind.Number => NumbersEqual(left, right),
            _ => true
        };
    }

    private static bool NumbersEqual(JsonElement left, JsonElement right)
    {
#if NET9_0_OR_GREATER
        try { return JsonElement.DeepEquals(left, right); }
        catch (ArgumentOutOfRangeException error) when (error.ParamName == "exponent")
        {
            // System.Text.Json limits exponents to Int32. JSON itself has no such limit.
        }
#endif
        return NumberKey(left.GetRawText()) == NumberKey(right.GetRawText());
    }


    // Compare decimal representations exactly, including exponents beyond decimal/double range.
    private static string NumberKey(string raw)
    {
        var text = raw.AsSpan();
        bool negative = text[0] == '-';
        if (negative) text = text[1..];
        int exponentIndex = text.IndexOfAny('e', 'E');
        BigInteger exponent = exponentIndex < 0
            ? BigInteger.Zero
            : BigInteger.Parse(text[(exponentIndex + 1)..], CultureInfo.InvariantCulture);
        if (exponentIndex >= 0) text = text[..exponentIndex];
        int dot = text.IndexOf('.');
        if (dot >= 0) exponent -= text.Length - dot - 1;
        string digits = text.ToString().Replace(".", "").TrimStart('0');
        if (digits.Length == 0) return "0";
        int end = digits.Length;
        while (end > 0 && digits[end - 1] == '0') { end--; exponent++; }
        return (negative ? "-" : "") + digits[..end] + "e" + exponent.ToString(CultureInfo.InvariantCulture);
    }

    private static Dictionary<string, JsonElement> Properties(JsonElement value) =>
        value.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);

    internal static bool Equal(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind) return false;
        if (left.ValueKind == JsonValueKind.Object)
        {
            var a = Properties(left);
            var b = Properties(right);
            return a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var other) && Equal(p.Value, other));
        }
        if (left.ValueKind == JsonValueKind.Array)
        {
            if (left.GetArrayLength() != right.GetArrayLength()) return false;
            var b = right.EnumerateArray();
            foreach (var item in left.EnumerateArray())
            {
                b.MoveNext();
                if (!Equal(item, b.Current)) return false;
            }
            return true;
        }
        return ScalarEqual(left, right);
    }

    private sealed class Comparison(JsonDiffOptions options)
    {
        internal List<JsonChange> Changes { get; } = [];
        internal JsonDiffStopReason? StopReason { get; private set; }

        internal void Walk(JsonElement? left, JsonElement? right, string path, int depth)
        {
            if (StopReason is not null) return;
            if (depth > options.MaxDepth)
            {
                StopReason = JsonDiffStopReason.MaxDepth;
                return;
            }
            if (left is null) { Add(JsonChangeKind.Added, path, null, right); return; }
            if (right is null) { Add(JsonChangeKind.Removed, path, left, null); return; }
            var a = left.Value;
            var b = right.Value;
            if (a.ValueKind != b.ValueKind) { Add(JsonChangeKind.Changed, path, a, b); return; }

            if (a.ValueKind is JsonValueKind.Object or JsonValueKind.Array && depth == options.MaxDepth)
            {
                if (!Equal(a, b)) StopReason = JsonDiffStopReason.MaxDepth;
                return;
            }

            if (a.ValueKind == JsonValueKind.Object)
            {
                var x = Properties(a);
                var y = Properties(b);
                foreach (string key in x.Keys.Union(y.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
                {
                    bool hasA = x.TryGetValue(key, out var oldValue);
                    bool hasB = y.TryGetValue(key, out var newValue);
                    Walk(hasA ? oldValue : null, hasB ? newValue : null, path + "/" + Escape(key), depth + 1);
                    if (StopReason is not null) break;
                }
            }
            else if (a.ValueKind == JsonValueKind.Array)
            {
                var x = a.EnumerateArray().ToArray();
                var y = b.EnumerateArray().ToArray();
                for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
                {
                    Walk(i < x.Length ? x[i] : null, i < y.Length ? y[i] : null,
                        path + "/" + i.ToString(CultureInfo.InvariantCulture), depth + 1);
                    if (StopReason is not null) break;
                }
            }
            else if (!ScalarEqual(a, b)) Add(JsonChangeKind.Changed, path, a, b);
        }

        private void Add(JsonChangeKind kind, string path, JsonElement? before, JsonElement? after)
        {
            if (Changes.Count >= options.MaxChanges) { StopReason = JsonDiffStopReason.MaxChanges; return; }
            Changes.Add(new JsonChange(kind, path, Serialize(before), Serialize(after)));
        }

        private string? Serialize(JsonElement? value) =>
            options.IncludeValues && value.HasValue ? JsonSerializer.Serialize(value.Value, ValueOptions) : null;
    }
}
