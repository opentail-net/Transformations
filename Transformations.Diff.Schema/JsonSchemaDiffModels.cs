using Transformations.Diff;

namespace Transformations.Diff.Schema;

/// <summary>The direction in which compatibility is assessed.</summary>
public enum SchemaCompatibilityDirection
{
    /// <summary>Previously valid requests must remain valid under the new schema.</summary>
    Requests,
    /// <summary>Responses allowed by the new schema must satisfy the old schema.</summary>
    Responses
}

/// <summary>A conservative assessment of the supported schema constraints.</summary>
public enum SchemaCompatibility
{
    /// <summary>Inclusion was established for the supported constraints.</summary>
    Compatible,
    /// <summary>A supported constraint may reject previously accepted values in the selected direction.</summary>
    PotentiallyBreaking,
    /// <summary>Unsupported rules or an incomplete report prevent assessment.</summary>
    Unknown
}

/// <summary>Controls structural reporting and compatibility direction.</summary>
public sealed record JsonSchemaDiffOptions
{
    /// <summary>Defaults to request compatibility.</summary>
    public SchemaCompatibilityDirection Direction { get; init; } = SchemaCompatibilityDirection.Requests;
    /// <summary>Include JSON values in the structural changes. Defaults to false.</summary>
    public bool IncludeValues { get; init; }
    /// <summary>Maximum structural changes to return.</summary>
    public int MaxChanges { get; init; } = 1000;
    /// <summary>Maximum structural comparison depth.</summary>
    public int MaxDepth { get; init; } = 64;
}

/// <summary>A compatibility finding at a schema pointer.</summary>
/// <param name="Path">JSON Pointer to the relevant schema keyword.</param>
/// <param name="Message">A description of the constraint or unsupported rule.</param>
public sealed record SchemaFinding(string Path, string Message);

/// <summary>Structural changes and directional compatibility findings.</summary>
public sealed class JsonSchemaDiffResult
{
    internal JsonSchemaDiffResult(JsonDiffResult structure, SchemaCompatibilityDirection direction,
        SchemaCompatibility compatibility, List<SchemaFinding> findings)
    {
        Structure = structure;
        Direction = direction;
        Compatibility = compatibility;
        Findings = findings.AsReadOnly();
    }

    /// <summary>Positional JSON changes, including annotation changes.</summary>
    public JsonDiffResult Structure { get; }
    /// <summary>The direction assessed.</summary>
    public SchemaCompatibilityDirection Direction { get; }
    /// <summary>The conservative compatibility assessment.</summary>
    public SchemaCompatibility Compatibility { get; }
    /// <summary>Reasons for potential breaks or unknown assessment.</summary>
    public IReadOnlyList<SchemaFinding> Findings { get; }
}
