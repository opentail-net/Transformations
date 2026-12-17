using System.Text.Json;
using System.Text.Json.Serialization;
using Transformations.Diff.Schema;

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
};

void Write(object value) => Console.WriteLine(JsonSerializer.Serialize(value, json));

try
{
    // JSON escaping can expand the two one-million-character schemas sixfold.
    const int maxInput = 12_100_000;
    var buffer = new char[8192];
    var input = new System.Text.StringBuilder();
    int read;
    while ((read = Console.In.Read(buffer, 0, buffer.Length)) > 0)
    {
        if (input.Length + read > maxInput)
        {
            Write(new { ok = false, error = "Input exceeds the size limit." });
            return 2;
        }
        input.Append(buffer, 0, read);
    }
    var request = JsonSerializer.Deserialize<SchemaRequest>(input.ToString(), json);
    if (request?.Before is null || request.After is null ||
        request.Before.Length > 1_000_000 || request.After.Length > 1_000_000)
    {
        Write(new { ok = false, error = "Two schemas of at most 1,000,000 characters are required." });
        return 2;
    }
    var direction = request.Direction switch
    {
        null or "requests" => SchemaCompatibilityDirection.Requests,
        "responses" => SchemaCompatibilityDirection.Responses,
        _ => throw new ArgumentException("Direction must be requests or responses.")
    };
    var result = JsonSchemaDiff.Compare(request.Before, request.After,
        new() { Direction = direction, MaxChanges = 100 });
    bool truncated = false;
    string Bound(string text)
    {
        if (text.Length <= 512) return text;
        truncated = true;
        return text[..512];
    }
    var changes = result.Structure.Changes.Select(c => new { c.Kind, Path = Bound(c.Path) }).ToArray();
    var findings = result.Findings.Take(100).Select(f => new { Path = Bound(f.Path), Message = Bound(f.Message) }).ToArray();
    Write(new
    {
        ok = true, result.Direction, result.Compatibility,
        structure = new { complete = result.Structure.IsComplete, result.Structure.StopReason, changes },
        findings, outputTruncated = truncated || !result.Structure.IsComplete || result.Findings.Count > 100
    });
    return 0;
}
catch (Exception ex) when (ex is JsonException or ArgumentException)
{
    Write(new { ok = false, error = "Invalid schema input or direction." });
    return 2;
}

internal sealed record SchemaRequest(string? Before, string? After, string? Direction);
