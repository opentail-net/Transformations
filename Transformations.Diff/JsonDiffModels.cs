namespace Transformations.Diff;

/// <summary>The kind of change at a JSON Pointer.</summary>
public enum JsonChangeKind
{
    /// <summary>A value exists only in the new document.</summary>
    Added,
    /// <summary>A value exists only in the old document.</summary>
    Removed,
    /// <summary>An existing value changed.</summary>
    Changed
}

/// <summary>Why comparison stopped before examining all differences.</summary>
public enum JsonDiffStopReason
{
    /// <summary>The configured maximum depth prevented further comparison.</summary>
    MaxDepth,
    /// <summary>The configured change limit was exceeded.</summary>
    MaxChanges
}

/// <summary>One change at a JSON Pointer. The empty pointer identifies the root.</summary>
/// <param name="Kind">The change kind.</param>
/// <param name="Path">The RFC 6901 pointer in the input documents.</param>
/// <param name="Before">The old JSON value, or null if absent or omitted.</param>
/// <param name="After">The new JSON value, or null if absent or omitted.</param>
public sealed record JsonChange(JsonChangeKind Kind, string Path, string? Before, string? After);

/// <summary>Settings for positional JSON comparison.</summary>
public sealed record JsonDiffOptions
{
    /// <summary>Include serialized values in changes. Defaults to false.</summary>
    public bool IncludeValues { get; init; }

    /// <summary>Maximum pointer depth at which to report changes, from 0 to 256. Defaults to 64.</summary>
    public int MaxDepth { get; init; } = 64;

    /// <summary>Maximum number of changes to return. Defaults to 1000.</summary>
    public int MaxChanges { get; init; } = 1000;
}

/// <summary>Changes in deterministic traversal order and any reason the comparison stopped.</summary>
public sealed class JsonDiffResult
{
    internal JsonDiffResult(List<JsonChange> changes, JsonDiffStopReason? stopReason)
    {
        Changes = changes.AsReadOnly();
        StopReason = stopReason;
    }

    /// <summary>The changes found before comparison stopped.</summary>
    public IReadOnlyList<JsonChange> Changes { get; }

    /// <summary>True when all differences were examined.</summary>
    public bool IsComplete => StopReason is null;

    /// <summary>The reason for an incomplete result, if any.</summary>
    public JsonDiffStopReason? StopReason { get; }
}
