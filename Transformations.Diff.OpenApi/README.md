# Transformations.Diff.OpenApi

Compare inline OpenAPI 3.1 JSON contracts using the directional JSON Schema
comparison in `Transformations.Diff.Schema`.

~~~csharp
using Transformations.Diff.OpenApi;

var result = OpenApiDiff.Compare(oldDocument, newDocument);
Console.WriteLine(result.Compatibility);
foreach (var finding in result.Findings)
    Console.WriteLine($"{finding.Path}: {finding.Message}");
~~~

The assessment matches operations by exact path and HTTP method. It compares
path and operation parameters by location and name, including operation-level
overrides, request body requirements, and inline `application/json` schemas
for requests and explicit response statuses. Request schemas are checked in
the old-to-new direction and response schemas in the new-to-old direction.
Removed operations, parameters, request media, or response statuses and newly
required inputs are reported as potential breaks. New response statuses and
media types are also flagged for review.

This is a conservative comparison of the supported wire-contract subset.
OpenAPI object references, non-JSON media, response ranges and defaults, security, servers,
parameter serialization settings, response headers, callbacks and other
unsupported contract fields produce an unknown assessment. Schema keywords
outside the schema package's supported subset also produce unknown when
compared. Directional readOnly/writeOnly annotations require separate review.
OpenAPI component references remain unsupported. Local pointers within an inline schema are handled by the schema package. No external references are fetched.

Documentation fields can appear in the structural report without affecting
compatibility. SDK generation, operation IDs, authentication, server behavior
and business semantics require separate review. The input must be a valid
OpenAPI document; this API does not perform full OpenAPI validation. JSON
input is limited to 1,000,000 characters per document, 128 nesting levels and
512 operations. Structural and finding limits can make an assessment unknown.

The OpenAPI 3.1 specification is available at
[spec.openapis.org](https://spec.openapis.org/oas/v3.1.1.html).