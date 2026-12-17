using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Transformations.Diff;
using Transformations.Diff.Indexing;
using Transformations.Diff.Markdown;
using Transformations.Diff.OpenApi;
using Transformations.Diff.SqlSchema;

const int maxText = 1_000_000;
const int maxInput = 18_100_000;
const int maxOutputBytes = 1_000_000;
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    MaxDepth = 256,
    Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
};

try
{
    var input = new StringBuilder();
    var buffer = new char[8192];
    int count;
    while ((count = Console.In.Read(buffer, 0, buffer.Length)) > 0)
    {
        if (input.Length + count > maxInput) throw new ArgumentException();
        input.Append(buffer, 0, count);
    }

    var request = JsonSerializer.Deserialize<DiffRequest>(input.ToString(), json)
        ?? throw new ArgumentException();
    if (request.Before?.Length > maxText || request.After?.Length > maxText ||
        request.Patch?.Length > maxText) throw new ArgumentException();

    string Before() => request.Before ?? throw new ArgumentException();
    string After() => request.After ?? throw new ArgumentException();
    T Read<T>(string text) where T : class => JsonSerializer.Deserialize<T>(text, json)
        ?? throw new ArgumentException();
    JsonElement Element(string text)
    {
        using var doc = JsonDocument.Parse(text, new() { MaxDepth = 256 });
        return doc.RootElement.Clone();
    }

    object result = request.Operation switch
    {
        "compare_json_payloads" => Payload(),
        "compare_markdown" => Markdown(),
        "compare_openapi" => OpenApi(),
        "compare_sql_schemas" => Sql(),
        "create_json_patch" => PatchCreate(),
        "apply_json_patch" => PatchApply(),
        "plan_incremental_index" => Index(),
        _ => throw new ArgumentException()
    };

    object Payload()
    {
        if (request.IgnorePaths?.Count > 100 || request.ArrayKeys?.Count > 100 ||
            request.IgnorePaths?.Any(p => p is null || p.Length > 4096) == true ||
            request.ArrayKeys?.Any(k => k is null || k.Path is null || k.Property is null ||
                k.Path.Length > 4096 || k.Property.Length > 4096) == true) throw new ArgumentException();
        var diff = JsonPayloadDiff.Compare(Before(), After(), new()
        {
            IgnorePaths = request.IgnorePaths ?? [],
            ArrayKeys = request.ArrayKeys ?? [],
            MaxChanges = 100
        });
        return new { ok = true, diff.IsComplete, diff.StopReason, diff.Changes };
    }

    object Markdown()
    {
        var diff = MarkdownDiff.Compare(Before(), After(), new() { MaxChanges = 100 });
        return new { ok = true, diff.IsComplete, diff.SourceTextDiffers, diff.Changes };
    }

    object OpenApi()
    {
        var diff = OpenApiDiff.Compare(Before(), After());
        return new
        {
            ok = true, diff.Compatibility,
            structure = new { diff.Structure.IsComplete, diff.Structure.StopReason, changes = diff.Structure.Changes.Take(100) },
            findings = diff.Findings.Take(100),
            outputTruncated = diff.Structure.Changes.Count > 100 || diff.Findings.Count > 100
        };
    }

    object Sql()
    {
        var diff = SqlSchemaDiff.Compare(Read<SqlSchema>(Before()), Read<SqlSchema>(After()), 100);
        return new { ok = true, diff.IsComplete, diff.Changes };
    }

    object PatchCreate()
    {
        var patches = JsonPatch.Create(Before(), After(), 100);
        return new { ok = true, forward = Element(patches.Forward.ToJson()), reverse = Element(patches.Reverse.ToJson()) };
    }

    object PatchApply()
    {
        var patch = JsonPatch.ParseDocument(request.Patch ?? throw new ArgumentException());
        if (patch.Operations.Count > 100) throw new ArgumentException();
        return new { ok = true, document = Element(JsonPatch.Apply(After(), patch)) };
    }

    object Index()
    {
        var plan = IncrementalIndexPlanner.Plan(request.Before is null ? null : Read<IndexSnapshot>(Before()),
            Read<IndexSnapshot>(After()));
        if (plan.Actions.Count > 100) throw new ArgumentException();
        return new { ok = true, plan };
    }

    using var output = new LimitedStream(maxOutputBytes);
    JsonSerializer.Serialize(output, result, json);
    Console.WriteLine(Encoding.UTF8.GetString(output.ToArray()));
    return 0;
}
catch (Exception ex) when (ex is not OutOfMemoryException)
{
    Console.WriteLine("""{"ok":false,"error":"Invalid input, unsupported comparison, or output limit exceeded."}""");
    return 2;
}

internal sealed record DiffRequest(string? Operation, string? Before, string? After, string? Patch,
    IReadOnlyList<string>? IgnorePaths, IReadOnlyList<JsonArrayKeyRule>? ArrayKeys);

internal sealed class LimitedStream(int limit) : MemoryStream
{
    public override void Write(byte[] buffer, int offset, int count)
    {
        if (Length + count > limit) throw new IOException();
        base.Write(buffer, offset, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (Length + buffer.Length > limit) throw new IOException();
        base.Write(buffer);
    }
}
