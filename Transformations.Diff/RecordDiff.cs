using System.Data;

namespace Transformations.Diff;

/// <summary>Compares in-memory database record snapshots using explicit, possibly composite keys.</summary>
public static class RecordDiff
{
    private static readonly HashSet<Type> SupportedTypes =
    [
        typeof(string), typeof(bool), typeof(char), typeof(byte), typeof(sbyte),
        typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong),
        typeof(float), typeof(double), typeof(decimal), typeof(DateTime), typeof(DateTimeOffset),
        typeof(TimeSpan), typeof(DateOnly), typeof(TimeOnly), typeof(Guid), typeof(byte[])
    ];

    /// <summary>
    /// Compares current rows of tables with the same column names and types. Keys must be non-null
    /// and unique in each table. Column order and row order do not affect matching.
    /// </summary>
    /// <remarks>Tables must not be modified during comparison. Deleted rows and pending edits are rejected.</remarks>
    public static RecordDiffResult Compare(DataTable before, DataTable after,
        IReadOnlyList<string> keyColumns, RecordDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(keyColumns);
        options ??= new();
        ArgumentNullException.ThrowIfNull(options.IgnoreColumns);
        if (options.MaxRows < 0 || options.MaxColumns < 1 || options.MaxChanges < 0)
            throw new ArgumentOutOfRangeException(nameof(options));
        if (before.Rows.Count > options.MaxRows || after.Rows.Count > options.MaxRows ||
            before.Columns.Count > options.MaxColumns || after.Columns.Count > options.MaxColumns)
            throw new ArgumentException("A table exceeds the configured row or column limit.");

        var leftColumns = Columns(before);
        var rightColumns = Columns(after);
        if (leftColumns.Count != rightColumns.Count ||
            leftColumns.Any(pair => !rightColumns.TryGetValue(pair.Key, out var column) ||
                column.DataType != pair.Value.DataType))
            throw new ArgumentException("Tables must have the same column names and types.");

        var keys = ValidateNames(keyColumns, leftColumns, nameof(keyColumns), allowEmpty: false);
        var ignored = ValidateNames(options.IgnoreColumns, leftColumns, nameof(options.IgnoreColumns), allowEmpty: true);
        if (keys.Overlaps(ignored))
            throw new ArgumentException("Key columns cannot be ignored.", nameof(options));

        var fields = leftColumns.Keys.Where(name => !keys.Contains(name) && !ignored.Contains(name)).ToArray();
        var keyNames = keyColumns.ToArray();
        var left = Snapshot(before, keyNames);
        var right = Snapshot(after, keyNames);
        var changes = new List<RecordChange>();

        bool Add(RecordChangeKind kind, object[] key, List<RecordFieldChange>? fieldsChanged = null)
        {
            if (changes.Count == options.MaxChanges) return false;
            var publicKey = Array.AsReadOnly(key.Select(Copy).ToArray());
            changes.Add(new(kind, publicKey, (fieldsChanged ?? []).AsReadOnly()));
            return true;
        }

        foreach (var (key, row) in left.Ordered)
        {
            if (!right.ByKey.TryGetValue(key, out var newRow))
            {
                if (!Add(RecordChangeKind.Removed, key)) return new(changes, false);
                continue;
            }
            var changed = new List<RecordFieldChange>();
            foreach (string field in fields)
            {
                object? oldValue = Value(row, field);
                object? newValue = Value(newRow, field);
                if (!Equal(oldValue, newValue))
                    changed.Add(new(field, options.IncludeValues ? CopyNullable(oldValue) : null,
                        options.IncludeValues ? CopyNullable(newValue) : null));
            }
            if (changed.Count != 0 && !Add(RecordChangeKind.Modified, key, changed)) return new(changes, false);
        }
        foreach (var (key, _) in right.Ordered)
            if (!left.ByKey.ContainsKey(key) && !Add(RecordChangeKind.Added, key))
                return new(changes, false);
        return new(changes, true);
    }

    private static Dictionary<string, DataColumn> Columns(DataTable table)
    {
        var result = new Dictionary<string, DataColumn>(StringComparer.Ordinal);
        foreach (DataColumn column in table.Columns)
        {
            if (!SupportedTypes.Contains(column.DataType))
                throw new ArgumentException($"Unsupported type for column '{column.ColumnName}'.");
            if (!result.TryAdd(column.ColumnName, column))
                throw new ArgumentException("Column names must be unique.");
        }
        return result;
    }

    private static HashSet<string> ValidateNames(IReadOnlyList<string> names,
        Dictionary<string, DataColumn> columns, string parameter, bool allowEmpty)
    {
        if (!allowEmpty && names.Count == 0) throw new ArgumentException("At least one key column is required.", parameter);
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (string name in names)
            if (string.IsNullOrEmpty(name) || !columns.ContainsKey(name) || !result.Add(name))
                throw new ArgumentException("Column names must exist and be unique, using exact casing.", parameter);
        return result;
    }

    private static RecordSnapshot Snapshot(DataTable table, string[] keyNames)
    {
        var snapshot = new RecordSnapshot();
        foreach (DataRow row in table.Rows)
        {
            if (!row.HasVersion(DataRowVersion.Current) || row.HasVersion(DataRowVersion.Proposed))
                throw new ArgumentException("Deleted rows and pending edits must be resolved before comparison.");
            var key = keyNames.Select(name => Value(row, name) is { } value ? Copy(value) :
                throw new ArgumentException("Record keys cannot contain database null.")).ToArray();
            if (!snapshot.ByKey.TryAdd(key, row))
                throw new ArgumentException("Duplicate record key in a snapshot.");
            snapshot.Ordered.Add((key, row));
        }
        return snapshot;
    }

    private static object? Value(DataRow row, string name)
    {
        var value = row[name, DataRowVersion.Current];
        return value is DBNull ? null : value;
    }

    private static bool Equal(object? left, object? right) =>
        left is byte[] a && right is byte[] b ? a.AsSpan().SequenceEqual(b) : Equals(left, right);

    private static object Copy(object value) => value is byte[] bytes ? bytes.ToArray() : value;
    private static object? CopyNullable(object? value) => value is null ? null : Copy(value);

    private sealed class RecordSnapshot
    {
        public Dictionary<object[], DataRow> ByKey { get; } = new(new KeyComparer());
        public List<(object[] Key, DataRow Row)> Ordered { get; } = [];
    }

    private sealed class KeyComparer : IEqualityComparer<object[]>
    {
        public bool Equals(object[]? left, object[]? right) =>
            ReferenceEquals(left, right) || left is not null && right is not null &&
            left.Length == right.Length && left.Zip(right).All(pair => Equal(pair.First, pair.Second));

        public int GetHashCode(object[] key)
        {
            var hash = new HashCode();
            foreach (object value in key)
            {
                if (value is byte[] bytes)
                {
                    foreach (byte b in bytes) hash.Add(b);
                }
                else hash.Add(value);
            }
            return hash.ToHashCode();
        }
    }
}