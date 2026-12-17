# Transformations.Diff.Schema.Tool

A read-only command-line adapter for Transformations.Diff.Schema. Install the
packed tool with the .NET 10 SDK and run transformations-schema-diff.

Send a single JSON object on standard input.

~~~json
{"before":"{\"type\":\"integer\"}","after":"{\"type\":\"number\"}","direction":"requests"}
~~~

The command writes one JSON result to standard output. Direction can be
requests or responses and defaults to requests. Results include structural
paths, compatibility and findings. Values are omitted. The report is limited
to 100 changes and 100 findings, with outputTruncated indicating shortened
output. Invalid input returns an error object and exit code 2. No network
access or file reads are required.
