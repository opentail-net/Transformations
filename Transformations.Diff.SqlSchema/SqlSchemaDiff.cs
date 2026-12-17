namespace Transformations.Diff.SqlSchema;

/// <summary>Compares materialized SQL schema metadata without connecting to a database.</summary>
public static class SqlSchemaDiff
{
    /// <summary>Compare two complete snapshots. Identifiers and expressions are compared ordinally.</summary>
    public static SqlSchemaDiffResult Compare(SqlSchema before, SqlSchema after, int maxChanges = 1000)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (maxChanges < 0) throw new ArgumentOutOfRangeException(nameof(maxChanges));
        var a = Validate(before);
        var b = Validate(after);
        var changes = new List<SqlSchemaChange>();
        bool complete = true;
        void Add(SqlChangeKind kind, string path, SqlChangeImpact impact, string message)
        {
            if (changes.Count == maxChanges) { complete = false; return; }
            changes.Add(new(kind, path, impact, message));
        }
        if (!StringComparer.Ordinal.Equals(before.Dialect, after.Dialect))
        {
            Add(SqlChangeKind.Changed, "/dialect", SqlChangeImpact.Unknown, "Snapshots use different SQL dialects.");
            return new(changes, complete);
        }
        foreach (var name in a.Keys.Union(b.Keys).OrderBy(n => n.Schema, StringComparer.Ordinal).ThenBy(n => n.Name, StringComparer.Ordinal))
        {
            string path = "/tables/" + Escape(name.Schema) + "/" + Escape(name.Name);
            if (!a.TryGetValue(name, out var oldTable))
            { Add(SqlChangeKind.Added, path, SqlChangeImpact.Compatible, "Table added."); continue; }
            if (!b.TryGetValue(name, out var newTable))
            { Add(SqlChangeKind.Removed, path, SqlChangeImpact.PotentialDataLoss, "Table removed; existing data and consumers may be affected."); continue; }

            CompareNamed(oldTable.Columns, newTable.Columns, c => c.Name, path + "/columns",
                (oldColumn, newColumn, at) =>
                {
                    if (oldColumn.Type != newColumn.Type)
                    {
                        var (impact, message) = TypeImpact(oldColumn.Type, newColumn.Type);
                        Add(SqlChangeKind.Changed, at + "/type", impact, message);
                    }
                    if (oldColumn.Nullable != newColumn.Nullable)
                        Add(SqlChangeKind.Changed, at + "/nullable",
                            newColumn.Nullable ? SqlChangeImpact.Compatible : SqlChangeImpact.Breaking,
                            newColumn.Nullable ? "Column now permits null." : "Existing nulls may violate the new requirement.");
                    if (!StringComparer.Ordinal.Equals(oldColumn.DefaultExpression, newColumn.DefaultExpression))
                        Add(SqlChangeKind.Changed, at + "/default", SqlChangeImpact.Review, "Default expression changed.");
                },
                column => column.Nullable ? SqlChangeImpact.Compatible :
                    string.IsNullOrEmpty(column.DefaultExpression) ? SqlChangeImpact.Breaking : SqlChangeImpact.Review,
                _ => SqlChangeImpact.PotentialDataLoss, Add);

            CompareNamed(oldTable.Keys, newTable.Keys, k => k.Name, path + "/keys",
                (x, y, at) =>
                {
                    if (x.IsPrimary != y.IsPrimary || !x.Columns.SequenceEqual(y.Columns, StringComparer.Ordinal))
                        Add(SqlChangeKind.Changed, at, SqlChangeImpact.Breaking, "Key definition changed.");
                }, _ => SqlChangeImpact.Breaking, _ => SqlChangeImpact.Breaking, Add);
            CompareNamed(oldTable.ForeignKeys, newTable.ForeignKeys, k => k.Name, path + "/foreignKeys",
                (x, y, at) =>
                {
                    if (x.Target != y.Target || !x.Columns.SequenceEqual(y.Columns, StringComparer.Ordinal) ||
                        !x.TargetColumns.SequenceEqual(y.TargetColumns, StringComparer.Ordinal))
                        Add(SqlChangeKind.Changed, at, SqlChangeImpact.Breaking, "Foreign key definition changed.");
                }, _ => SqlChangeImpact.Breaking, _ => SqlChangeImpact.Review, Add);
            CompareNamed(oldTable.Indexes, newTable.Indexes, k => k.Name, path + "/indexes",
                (x, y, at) =>
                {
                    if (x.Unique != y.Unique || !x.Columns.SequenceEqual(y.Columns, StringComparer.Ordinal))
                        Add(SqlChangeKind.Changed, at, y.Unique ? SqlChangeImpact.Breaking : SqlChangeImpact.Review,
                            "Index definition changed.");
                }, x => x.Unique ? SqlChangeImpact.Breaking : SqlChangeImpact.Compatible,
                _ => SqlChangeImpact.Review, Add);
        }
        return new(changes, complete);
    }

    private static (SqlChangeImpact, string) TypeImpact(SqlColumnType before, SqlColumnType after)
    {
        if (!StringComparer.Ordinal.Equals(before.Name, after.Name))
            return (SqlChangeImpact.Unknown, "Provider type changed; conversion requires review.");
        string type = before.Name.ToLowerInvariant();
        bool variable = type is "varchar" or "nvarchar" or "varbinary" or "character varying" or "binary varying";
        if (variable && before.Length is { } a && after.Length is { } b &&
            before.Precision == after.Precision && before.Scale == after.Scale)
        {
            long oldLength = a == -1 ? long.MaxValue : a;
            long newLength = b == -1 ? long.MaxValue : b;
            return newLength >= oldLength
                ? (SqlChangeImpact.Compatible, "Variable-length capacity increased.")
                : (SqlChangeImpact.PotentialDataLoss, "Variable-length capacity decreased.");
        }
        if (type is "decimal" or "numeric" && before.Precision is { } p && before.Scale is { } s &&
            after.Precision is { } q && after.Scale is { } t && before.Length == after.Length)
            return q - t >= p - s && t >= s
                ? (SqlChangeImpact.Compatible, "Decimal capacity increased.")
                : (SqlChangeImpact.PotentialDataLoss, "Decimal precision or scale may be lost.");
        return (SqlChangeImpact.Unknown, "Type dimensions changed; conversion requires review.");
    }

    private static void CompareNamed<T>(IReadOnlyList<T> before, IReadOnlyList<T> after, Func<T, string> name,
        string path, Action<T, T, string> compare, Func<T, SqlChangeImpact> added, Func<T, SqlChangeImpact> removed,
        Action<SqlChangeKind, string, SqlChangeImpact, string> report)
    {
        var a = before.ToDictionary(name, StringComparer.Ordinal);
        var b = after.ToDictionary(name, StringComparer.Ordinal);
        foreach (string key in a.Keys.Union(b.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            string at = path + "/" + Escape(key);
            if (!a.TryGetValue(key, out var x)) report(SqlChangeKind.Added, at, added(b[key]), "Item added.");
            else if (!b.TryGetValue(key, out var y)) report(SqlChangeKind.Removed, at, removed(x), "Item removed.");
            else compare(x, y, at);
        }
    }

    private static Dictionary<SqlTableName, SqlTable> Validate(SqlSchema schema)
    {
        if (string.IsNullOrWhiteSpace(schema.Dialect) || schema.Tables is null || schema.Tables.Count > 1024)
            throw new ArgumentException("A dialect and at most 1,024 tables are required.");
        var tables = new Dictionary<SqlTableName, SqlTable>();
        foreach (var table in schema.Tables)
        {
            if (table?.Name is null || string.IsNullOrWhiteSpace(table.Name.Schema) || string.IsNullOrWhiteSpace(table.Name.Name) ||
                !tables.TryAdd(table.Name, table))
                throw new ArgumentException("Table names must be nonempty and unique.");
            if (table.Columns is null || table.Columns.Count > 1024 || table.Keys is null || table.Keys.Count > 1024 ||
                table.ForeignKeys is null || table.ForeignKeys.Count > 1024 || table.Indexes is null || table.Indexes.Count > 1024)
                throw new ArgumentException("A table exceeds the supported metadata limits.");
            var columns = Names(table.Columns, c => c?.Name);
            foreach (var column in table.Columns)
            {
                var type = column.Type;
                if (type is null || string.IsNullOrWhiteSpace(type.Name) || type.Length is 0 or < -1 ||
                    type.Precision is <= 0 || type.Scale is < 0 ||
                    type.Scale.HasValue && (!type.Precision.HasValue || type.Scale > type.Precision))
                    throw new ArgumentException("Invalid SQL column type dimensions.");
            }
            Names(table.Keys, k => k?.Name);
            Names(table.ForeignKeys, k => k?.Name);
            Names(table.Indexes, k => k?.Name);
            if (table.Keys.Count(k => k.IsPrimary) > 1) throw new ArgumentException("A table can have only one primary key.");
            foreach (var key in table.Keys) Columns(key.Columns, columns);
            foreach (var key in table.ForeignKeys) Columns(key.Columns, columns);
            foreach (var index in table.Indexes) Columns(index.Columns, columns);
        }
        foreach (var table in tables.Values)
            foreach (var key in table.ForeignKeys)
            {
                if (key.Target is null || !tables.TryGetValue(key.Target, out var target) ||
                    key.TargetColumns is null || key.Columns.Count != key.TargetColumns.Count)
                    throw new ArgumentException("Foreign keys must reference a table and matching columns in the snapshot.");
                Columns(key.TargetColumns, Names(target.Columns, c => c.Name));
            }
        return tables;
    }

    private static HashSet<string> Names<T>(IReadOnlyList<T> items, Func<T, string?> name)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
            if (string.IsNullOrWhiteSpace(name(item)) || !names.Add(name(item)!))
                throw new ArgumentException("Metadata names must be nonempty and unique.");
        return names;
    }

    private static void Columns(IReadOnlyList<string>? list, HashSet<string> available)
    {
        if (list is null || list.Count == 0 || list.Count > available.Count ||
            list.Any(n => n is null || !available.Contains(n)) || list.Distinct(StringComparer.Ordinal).Count() != list.Count)
            throw new ArgumentException("Key and index columns must be nonempty, unique and present in the table.");
    }

    private static string Escape(string name) => name.Replace("~", "~0").Replace("/", "~1");
}