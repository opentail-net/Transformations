# Local diff tool

The .NET 10 tool `transformations-diff` reads one JSON request from standard input
and writes one JSON response to standard output. It makes no network calls and
does not access databases or write files.

Requests contain `operation`, `before` and `after` strings. Supported operations
are `compare_json_payloads`, `compare_markdown`, `compare_openapi`,
`compare_sql_schemas`, `create_json_patch`, `apply_json_patch` and
`plan_incremental_index`. SQL schemas and index snapshots are JSON-encoded
Transformations model objects. Index planning permits a null before snapshot.
Patch application takes the document in `after` and the JSON patch text in
`patch`. Patch creation returns forward and reverse patches containing values.
Payload comparison optionally accepts `ignorePaths` and `arrayKeys` (objects
with `path` and `property`). Other comparison reports omit source values.

Each text input is limited to 1,000,000 characters. Reports are limited to 100
changes or actions and 1,000,000 UTF-8 bytes. An oversized or invalid request
returns `ok: false` and exits with code 2. Comparison results expose completeness
where supported. SQL comparisons operate on materialized metadata only.
OpenAPI support is limited to the subset supported by Transformations.Diff.OpenApi.

Install from a trusted feed containing this tool:

```sh
dotnet tool install --global Transformations.Diff.Tool --add-source <feed>
```

For local development, pack this tool into a local feed first. Its dependencies
are included in the tool package. The separate schema tool handles JSON Schema
compatibility comparisons.
