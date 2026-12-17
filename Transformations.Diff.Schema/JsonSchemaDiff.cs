using System.Text.Json;
using Transformations.Diff;

namespace Transformations.Diff.Schema;

/// <summary>Compares JSON Schema structure and assesses supported validation constraints.</summary>
public static class JsonSchemaDiff
{
    private const int MaxInputCharacters = 1_000_000;

    /// <summary>
    /// Compares two JSON Schema 2020-12 documents. Unsupported keywords produce an unknown assessment.
    /// This method resolves supported local pointers and does not perform full meta-schema validation or fetch references.
    /// </summary>
    public static JsonSchemaDiffResult Compare(string before, string after, JsonSchemaDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        options ??= new();
        if (!Enum.IsDefined(options.Direction)) throw new ArgumentOutOfRangeException(nameof(options));
        if (before.Length > MaxInputCharacters || after.Length > MaxInputCharacters)
            throw new JsonException("Schema exceeds the supported input size.");

        var parseOptions = new JsonDocumentOptions { MaxDepth = 128 };
        using var a = JsonDocument.Parse(before, parseOptions);
        using var b = JsonDocument.Parse(after, parseOptions);
        // The shared comparator also rejects duplicate properties throughout both documents.
        var structure = JsonDiff.Compare(a.RootElement, b.RootElement, new()
        {
            IncludeValues = options.IncludeValues,
            MaxChanges = options.MaxChanges,
            MaxDepth = options.MaxDepth
        });

        var beforeUnsupported = new List<SchemaFinding>();
        var afterUnsupported = new List<SchemaFinding>();
        var oldSchema = new SchemaReader(beforeUnsupported).Read(a.RootElement);
        var newSchema = new SchemaReader(afterUnsupported).Read(b.RootElement);
        var findings = new List<SchemaFinding>();
        foreach (var f in beforeUnsupported) findings.Add(f with { Message = "Before schema: " + f.Message });
        foreach (var f in afterUnsupported) findings.Add(f with { Message = "After schema: " + f.Message });
        if (!structure.IsComplete) findings.Add(new("", "Structural comparison reached its configured limit."));
        if (findings.Count > 0)
            return new(structure, options.Direction, SchemaCompatibility.Unknown, findings);

        var source = options.Direction == SchemaCompatibilityDirection.Requests ? oldSchema : newSchema;
        var target = options.Direction == SchemaCompatibilityDirection.Requests ? newSchema : oldSchema;
        new InclusionCheck(findings).Check(source, target, "");
        return new(structure, options.Direction, findings.Count == 0
            ? SchemaCompatibility.Compatible : SchemaCompatibility.PotentiallyBreaking, findings);
    }

    // Prove that every value accepted by source is accepted by target. Failure to prove
    // inclusion is reported as a potential break, including for unsatisfiable schemas.
    private sealed class InclusionCheck(List<SchemaFinding> findings)
    {
        private static readonly SchemaNode Universal = new();

        private void Add(string path, string message)
        {
            if (findings.Count < 100) findings.Add(new(path, message));
        }

        internal void Check(SchemaNode source, SchemaNode target, string path)
        {
            var types = source.EffectiveTypes;
            if (types == InstanceTypes.None) return;
            if ((types & ~target.Types) != 0)
                Add(target.Types == InstanceTypes.None ? path : path + "/type",
                    "The target may reject a type allowed by the source.");

            if (target.Values is not null &&
                (source.Values is null || !source.Values.IsSubsetOf(target.Values)))
                Add(path + "/" + target.ValuesKeyword, "The target restricts values beyond the source enumeration.");

            var common = types & target.Types;
            if ((common & InstanceTypes.Number) != 0)
            {
                Lower(source.Minimum, target.Minimum, path + "/minimum");
                Upper(source.Maximum, target.Maximum, path + "/maximum");
            }
            if ((common & InstanceTypes.String) != 0)
            {
                Lower(source.MinLength ?? 0, target.MinLength, path + "/minLength");
                Upper(source.MaxLength, target.MaxLength, path + "/maxLength");
            }
            if ((common & InstanceTypes.Array) != 0)
            {
                Lower(source.MinItems ?? 0, target.MinItems, path + "/minItems");
                Upper(source.MaxItems, target.MaxItems, path + "/maxItems");
                if (target.Items is not null) Check(source.Items ?? Universal, target.Items, path + "/items");
            }
            if ((common & InstanceTypes.Object) == 0) return;

            foreach (string name in target.Required.Order(StringComparer.Ordinal))
                if (!source.Required.Contains(name))
                    Add(path + "/required", "The target requires property '" + name + "', which the source may omit.");

            foreach (var (name, targetProperty) in target.Properties.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (source.Properties.TryGetValue(name, out var sourceProperty))
                    Check(sourceProperty, targetProperty, path + "/properties/" + SchemaReader.Escape(name));
                else if (source.AdditionalProperties)
                    Check(Universal, targetProperty, path + "/properties/" + SchemaReader.Escape(name));
            }

            if (!target.AdditionalProperties)
            {
                if (source.AdditionalProperties)
                    Add(path + "/additionalProperties", "The target disallows undeclared properties allowed by the source.");
                foreach (var (name, property) in source.Properties.OrderBy(p => p.Key, StringComparer.Ordinal))
                    if (!target.Properties.ContainsKey(name) && property.EffectiveTypes != InstanceTypes.None)
                        Add(path + "/additionalProperties", "The target may reject source property '" + name + "'.");
            }
        }

        private void Lower(decimal? source, decimal? target, string path)
        {
            if (target is not null && (source is null || source < target))
                Add(path, "The target raises the minimum allowed value or size.");
        }

        private void Upper(decimal? source, decimal? target, string path)
        {
            if (target is not null && (source is null || source > target))
                Add(path, "The target lowers the maximum allowed value or size.");
        }
    }
}
