# Transformations.Diff

Compare JSON snapshots and report added, removed, and changed values using RFC 6901 JSON Pointers.

```csharp
using Transformations.Diff;

var result = JsonDiff.Compare(
    """{"customer":{"postcode":"IP1 2AB"}}""",
    """{"customer":{"postcode":"IP1 3CD"}}""",
    new JsonDiffOptions { IncludeValues = true });

foreach (var change in result.Changes)
    Console.WriteLine($"{change.Kind} {change.Path}");

Console.WriteLine(JsonDiffFormatter.Format(result, includeValues: true));
```

Object properties are compared without regard to order. Strings are ordinal and numbers are compared by decimal value without rounding. Arrays are compared by position. An insertion can therefore produce several changes. Type replacements and added or removed subtrees are reported once at their location. The empty pointer represents the root.

Values are omitted by default. Set `IncludeValues` to capture them and request them separately when formatting. Captured JSON null is the string `"null"`, while a missing or omitted value is a C# null. Paths can contain sensitive property names, so review them before sharing.

`MaxDepth` and `MaxChanges` bound the report. Check `IsComplete` and `StopReason` before interpreting an empty or partial result. Inputs with duplicate property names, numbers longer than 4,096 characters, or depth beyond 256 are rejected with `JsonException`. The string overload also rejects malformed JSON.

JsonDiff reports changes for review. It does not generate or apply JSON Patch, match array records by identity, or redact values. Use an allowlist or redaction policy before including values in external reports.

## API payload policies

Use `JsonPayloadDiff` when arrays contain records with stable string IDs or when
volatile fields should be ignored.

```csharp
var result = JsonPayloadDiff.Compare(oldJson, newJson, new JsonPayloadDiffOptions
{
    ArrayKeys = [new("/customers", "id")],
    IgnorePaths = ["/requestId", "/customers/*/updatedAt"]
});

foreach (var change in result.Changes)
    Console.WriteLine($"{change.Kind} {change.BeforePath} -> {change.AfterPath}");
```

Paths are JSON Pointers with an entire `*` segment matching one segment.
The empty path identifies the root. Ignore rules match the physical paths in
either input, including when keyed records move. Array key rules must not overlap.
Each examined keyed array requires unique, nonempty string IDs, including in
added, removed or replaced containers. Records are matched
by ID, so reordering alone produces no changes. Paths refer to physical indices
in each input. Arrays without a key rule are compared by position.

`PossibleShapeChange` flags object property additions or removals and JSON
type changes. It is a review hint and does not establish API compatibility.
Values are omitted by default. When values are requested, containers are withheld
if any ignore rules are configured, to avoid exposing ignored descendants.
Paths and scalar values can still be sensitive. Check `IsComplete` and
`StopReason` when using depth or change limits. A depth limit can conservatively
report incomplete comparison even if differences lie in ignored fields.

## Incremental indexing

```csharp
using Transformations.Diff.Indexing;

var before = new IndexSnapshot("doc-1", "rev-1", "pipeline-v1", true,
    [IndexChunk.Create("intro", "Original text")]);
var after = new IndexSnapshot("doc-1", "rev-2", "pipeline-v1", true,
    [IndexChunk.Create("intro", "Updated text")]);

var plan = IncrementalIndexPlanner.Plan(before, after);
if (plan.CanApply)
    foreach (var action in plan.Actions)
        Console.WriteLine($"{action.Kind}: {action.Chunk.Id}");
```

The caller supplies stable chunk IDs, ordered inventories and a pipeline version
covering chunking and embedding configuration. Hashes from `IndexChunk.Create`
use exact UTF-8 text. Supply canonical metadata when metadata changes matter.
A pipeline version or content change requires re-embedding. Position or metadata
changes require an update. Missing chunks are deleted only when both inventories
are complete. Incomplete inventories produce no actions.

The planner performs no storage or embedding operations. Before applying a plan,
check its expected revision and pipeline version against the current stored
state atomically, then persist the target versions with the changes. The caller
is responsible for retries, obtaining authoritative inventories and supplying
new content to the embedding service.

## Database record snapshots

Compare two in-memory `DataTable` snapshots with explicit key columns.

~~~csharp
var result = RecordDiff.Compare(previousCustomers, currentCustomers,
    ["TenantId", "CustomerId"], new RecordDiffOptions
    {
        IgnoreColumns = ["UpdatedAt"],
        IncludeValues = true
    });

if (result.IsComplete)
    foreach (var change in result.Changes)
        Console.WriteLine($"{change.Kind}: {string.Join(", ", change.Key)}");
~~~

Rows match by the ordered key values, including composite and binary keys.
Modified records report changed columns. Added and removed records report the
key only. Values are omitted by default. Keys are always included and may be
sensitive, so review them before logging.

Both tables must have the same column names and types. Column and row order
do not affect matching. Null keys, duplicate keys, deleted rows, pending edits
and unsupported column types are rejected. Resolve edits and supply complete
snapshots before comparing. Strings use ordinal equality and binary values
use content equality. Other supported scalar values use .NET equality.
Database collation and type conversions are the caller's responsibility.

The default limits are 10,000 rows and 256 columns per table and 1,000
reported record changes. Check `IsComplete` before using the result.
The limits do not bound the size of individual values. The caller owns the
tables and must keep them unchanged during comparison. The API performs no
database access or writes.

## Reversible JSON patches

~~~csharp
using Transformations.Diff;

var pair = JsonPatch.Create(oldJson, newJson);
string updated = JsonPatch.Apply(oldJson, pair.Forward);
string restored = JsonPatch.Apply(updated, pair.Reverse);
string rfc6902 = pair.Forward.ToJson();
~~~

Creation generates ordered add, remove and replace operations and an inverse
patch for the exact resulting snapshot. The parser also accepts test operations.
Move and copy operations are rejected. Root replacement is supported. Removing
the root is rejected because the result would have no JSON document.

Patches contain values, including removed values in the reverse patch. Treat
them as sensitive. Apply to the expected snapshot and use test operations or
an external revision check to guard against stale data. Application operates on
a private copy and fails without changing the input. Creation throws rather
than returning an incomplete patch when the operation limit is reached.

Creation inputs are limited to 1,000,000 characters and 128 nesting levels. Applied documents are limited to 8,000,000 characters and parsed patches to 16,000,000. The default creation limit is 1,000 operations, with a maximum of 10,000. Pointers are limited to 4,096 characters and 1,000,000 characters in total for generated patches.
