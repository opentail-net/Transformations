# Transformations.Diff.Schema

Compare JSON Schema 2020-12 documents and assess whether the supported
validation constraints may break consumers.

~~~csharp
using Transformations.Diff.Schema;

var result = JsonSchemaDiff.Compare(oldSchema, newSchema, new JsonSchemaDiffOptions
{
    Direction = SchemaCompatibilityDirection.Requests
});

foreach (var change in result.Structure.Changes)
    Console.WriteLine($"{change.Kind} {change.Path}");

Console.WriteLine(result.Compatibility);
foreach (var finding in result.Findings)
    Console.WriteLine($"{finding.Path} {finding.Message}");
~~~

Requests require every previously accepted instance to remain accepted.
Responses require every instance allowed by the new schema to satisfy the old
schema. The default direction is requests.

## Assessment

- Compatible means inclusion was established for the supported validation rules.
- PotentiallyBreaking means inclusion could not be established from a supported
  constraint. Interacting constraints or an unsatisfiable schema can make a
  reported risk impossible in practice.
- Unknown means an unsupported keyword, unsupported dialect, numeric
  representation or structural report limit prevented assessment.

Supported rules include boolean schemas, types, scalar enum and const,
properties, required, boolean additionalProperties, items, inclusive numeric
bounds, string lengths and array lengths. Numbers must be exactly representable
as .NET decimals for compatibility assessment. Known annotations such as title,
description and default do not affect validation compatibility.
Local JSON Pointer references and `$defs` are supported for acyclic schemas
without resource identifiers or validation siblings. Composition, external
references, anchors, dynamic references, patterns, formats and other unsupported
keywords produce unknown, even when unchanged. No external references are fetched.
Local expansion is bounded by the schema node and depth limits.

The structural report uses positional JSON comparison, so reordering a required
array can appear in the report while remaining compatible. Values are omitted
by default. Paths and opt-in values can contain sensitive information.

Inputs must be valid schemas for the chosen dialect. The reader checks supported
keyword shapes but is not a full meta-schema validator. Each input is limited
to 1,000,000 characters, 128 JSON nesting levels and 4,096 schema nodes.
The structural report has configurable depth and change limits. This assessment
covers JSON validation only. API behavior, serialization, business rules and
OpenAPI-specific semantics require separate review.
