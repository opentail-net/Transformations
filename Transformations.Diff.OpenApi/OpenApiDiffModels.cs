using Transformations.Diff;
using Transformations.Diff.Schema;

namespace Transformations.Diff.OpenApi;

/// <summary>A contract finding at a JSON Pointer in an OpenAPI document.</summary>
/// <param name="Path">The pointer to the relevant contract element.</param>
/// <param name="Compatibility">The assessment for this finding.</param>
/// <param name="Message">A reason for the assessment.</param>
public sealed record OpenApiFinding(string Path, SchemaCompatibility Compatibility, string Message);

/// <summary>Structural changes and a conservative assessment of supported OpenAPI contracts.</summary>
public sealed class OpenApiDiffResult
{
    internal OpenApiDiffResult(JsonDiffResult structure, List<OpenApiFinding> findings)
    {
        Structure = structure;
        Findings = findings.AsReadOnly();
        Compatibility = findings.Any(f => f.Compatibility == SchemaCompatibility.Unknown)
            ? SchemaCompatibility.Unknown
            : findings.Count > 0 ? SchemaCompatibility.PotentiallyBreaking : SchemaCompatibility.Compatible;
    }

    /// <summary>Positional JSON changes, including documentation changes.</summary>
    public JsonDiffResult Structure { get; }

    /// <summary>The assessment for the supported contract subset.</summary>
    public SchemaCompatibility Compatibility { get; }

    /// <summary>Potential breaks and unsupported features.</summary>
    public IReadOnlyList<OpenApiFinding> Findings { get; }
}