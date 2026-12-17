# Transformations.Diff.SqlSchema

Compare materialized SQL schema snapshots without connecting to a database or
generating migrations.

~~~csharp
using Transformations.Diff.SqlSchema;

var name = new SqlTableName("dbo", "Customer");
var before = new SqlSchema("sqlserver", [
    new SqlTable(name, [new("Id", new("int"), false), new("Name", new("varchar", 100), true)])
]);
var after = new SqlSchema("sqlserver", [
    new SqlTable(name, [new("Id", new("int"), false), new("Name", new("varchar", 200), false)])
]);
var result = SqlSchemaDiff.Compare(before, after);
foreach (var change in result.Changes)
    Console.WriteLine($"{change.Path}: {change.Impact} — {change.Message}");
~~~

The model covers tables, columns, primary and unique keys, foreign keys and
indexes with ordered key columns. Identifier and default-expression comparison
is ordinal. Supply complete snapshots with consistent provider type names and
dialect identifiers. Renames are reported as removal and addition. Foreign keys
must reference tables and columns present in the snapshot.

Impacts are conservative hints. Variable-length capacity changes for varchar,
nvarchar, varbinary, character varying and binary varying, and decimal/numeric
precision and scale changes, receive capacity assessments. Length -1 denotes
unbounded. Other type conversions require review. Tightened nullability, added
required columns, and new constraints can affect existing data. Removed tables
and columns may lose data. Different dialects produce an unknown assessment.

The model does not capture check constraints, computed columns, identity
settings, collations, index filters/includes, triggers, permissions or views.
The caller must review these separately and must not infer full migration safety
from a compatible result. No database introspection or DDL parser is included.
Check `IsComplete` when the change limit is reached. The input is limited to
1,024 tables and 1,024 columns, keys, foreign keys and indexes per table.