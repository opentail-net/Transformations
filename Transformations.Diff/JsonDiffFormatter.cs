using System.Text;
using System.Text.Json;

namespace Transformations.Diff;

/// <summary>Formats a JSON diff for review.</summary>
public static class JsonDiffFormatter
{
    /// <summary>Formats changes. Values are omitted unless explicitly requested and captured.</summary>
    public static string Format(JsonDiffResult result, bool includeValues = false)
    {
        ArgumentNullException.ThrowIfNull(result);
        var text = new StringBuilder();
        foreach (var change in result.Changes)
        {
            string path = change.Path.Length == 0 ? "(root)"
                : change.Path.Any(char.IsControl) ? JsonSerializer.Serialize(change.Path) : change.Path;
            text.Append(change.Kind).Append(' ').Append(path);
            if (includeValues)
            {
                if (change.Before is not null) text.Append("  Old: ").Append(change.Before);
                if (change.After is not null) text.Append("  New: ").Append(change.After);
            }
            text.AppendLine();
        }
        if (!result.IsComplete) text.Append("Comparison incomplete: ").Append(result.StopReason).AppendLine();
        return text.ToString().TrimEnd();
    }
}
