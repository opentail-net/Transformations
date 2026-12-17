namespace Transformations.Diff;

/// <summary>How a keyed database record changed between two snapshots.</summary>
public enum RecordChangeKind
{
    /// <summary>The key occurs only in the new snapshot.</summary>
    Added,
    /// <summary>The key occurs only in the old snapshot.</summary>
    Removed,
    /// <summary>One or more non-key columns changed.</summary>
    Modified
}

/// <summary>A changed column in a record present in both snapshots.</summary>
/// <param name="Column">The column name.</param>
/// <param name="Before">The old value when requested, otherwise null. Database null is represented by null.</param>
/// <param name="After">The new value when requested, otherwise null. Database null is represented by null.</param>
public sealed record RecordFieldChange(string Column, object? Before, object? After);

/// <summary>A record change identified by its ordered key values.</summary>
/// <param name="Kind">The kind of change.</param>
/// <param name="Key">Key values in the order of the requested key columns. Keys can contain sensitive data.</param>
/// <param name="Fields">Changed columns for modified records; empty for added and removed records.</param>
public sealed record RecordChange(RecordChangeKind Kind, IReadOnlyList<object> Key, IReadOnlyList<RecordFieldChange> Fields);

/// <summary>Limits and policies for comparing two in-memory record snapshots.</summary>
public sealed record RecordDiffOptions
{
    /// <summary>Columns to exclude from value comparison. Key columns cannot be excluded.</summary>
    public IReadOnlyList<string> IgnoreColumns { get; init; } = [];

    /// <summary>Include old and new values for changed columns. Defaults to false.</summary>
    public bool IncludeValues { get; init; }

    /// <summary>Maximum rows allowed in each input table.</summary>
    public int MaxRows { get; init; } = 10_000;

    /// <summary>Maximum columns allowed in each input table.</summary>
    public int MaxColumns { get; init; } = 256;

    /// <summary>Maximum record changes returned. An exceeded limit makes the result incomplete.</summary>
    public int MaxChanges { get; init; } = 1_000;
}

/// <summary>Record changes in source row order, followed by additions in destination row order.</summary>
public sealed class RecordDiffResult
{
    internal RecordDiffResult(List<RecordChange> changes, bool isComplete)
    {
        Changes = changes.AsReadOnly();
        IsComplete = isComplete;
    }

    /// <summary>Changes found before the limit was reached.</summary>
    public IReadOnlyList<RecordChange> Changes { get; }

    /// <summary>True when all records were compared.</summary>
    public bool IsComplete { get; }
}