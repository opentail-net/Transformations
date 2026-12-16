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

The API reports changes for review. It does not generate or apply JSON Patch, match array records by identity, or redact values. Use an allowlist or redaction policy before including values in external reports.
