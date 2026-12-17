namespace Transformations.Diff.SqlSchema;

/// <summary>A case-sensitive, schema-qualified table identifier.</summary>
public sealed record SqlTableName(string Schema, string Name);

/// <summary>Provider type name and optional dimensions. Length -1 denotes an unbounded variable-length type.</summary>
public sealed record SqlColumnType(string Name, int? Length = null, int? Precision = null, int? Scale = null);

/// <summary>A column in a materialized table schema.</summary>
public sealed record SqlColumn(string Name, SqlColumnType Type, bool Nullable, string? DefaultExpression = null);

/// <summary>A named primary or unique key. Column order is significant.</summary>
public sealed record SqlKey(string Name, IReadOnlyList<string> Columns, bool IsPrimary = false);

/// <summary>A named foreign key with ordered source and target columns.</summary>
public sealed record SqlForeignKey(string Name, IReadOnlyList<string> Columns, SqlTableName Target,
    IReadOnlyList<string> TargetColumns);

/// <summary>A named index with ordered key columns.</summary>
public sealed record SqlIndex(string Name, IReadOnlyList<string> Columns, bool Unique = false);

/// <summary>A table and its modeled constraints and indexes.</summary>
public sealed record SqlTable(SqlTableName Name, IReadOnlyList<SqlColumn> Columns)
{
    /// <summary>Primary and unique keys.</summary>
    public IReadOnlyList<SqlKey> Keys { get; init; } = [];
    /// <summary>Foreign keys.</summary>
    public IReadOnlyList<SqlForeignKey> ForeignKeys { get; init; } = [];
    /// <summary>Indexes, excluding those represented as keys.</summary>
    public IReadOnlyList<SqlIndex> Indexes { get; init; } = [];
}

/// <summary>A complete snapshot for one SQL dialect. Names and expressions are supplied by the caller.</summary>
public sealed record SqlSchema(string Dialect, IReadOnlyList<SqlTable> Tables);

/// <summary>The structural kind of a schema change.</summary>
public enum SqlChangeKind
{
    /// <summary>An item was added.</summary>
    Added,
    /// <summary>An item was removed.</summary>
    Removed,
    /// <summary>An existing item changed.</summary>
    Changed
}

/// <summary>A conservative indication of the migration implications.</summary>
public enum SqlChangeImpact
{
    /// <summary>The modeled change is usually compatible.</summary>
    Compatible,
    /// <summary>The change requires human review.</summary>
    Review,
    /// <summary>Existing consumers or rows may violate the new contract.</summary>
    Breaking,
    /// <summary>Existing data may be lost or truncated.</summary>
    PotentialDataLoss,
    /// <summary>The modeled information cannot establish the impact.</summary>
    Unknown
}

/// <summary>One change, identified by an escaped logical path.</summary>
public sealed record SqlSchemaChange(SqlChangeKind Kind, string Path, SqlChangeImpact Impact, string Message);

/// <summary>Schema changes and whether the requested report was complete.</summary>
public sealed class SqlSchemaDiffResult
{
    internal SqlSchemaDiffResult(List<SqlSchemaChange> changes, bool complete)
    {
        Changes = changes.AsReadOnly();
        IsComplete = complete;
    }

    /// <summary>Changes in deterministic traversal order.</summary>
    public IReadOnlyList<SqlSchemaChange> Changes { get; }

    /// <summary>False when the configured change limit was exceeded.</summary>
    public bool IsComplete { get; }
}