using Transformations.Text;

namespace Transformations.Diff.Markdown;

/// <summary>Section changes. Multiple flags can apply to the same section.</summary>
[Flags]
public enum MarkdownChangeKind
{
    /// <summary>A new section.</summary>
    Added = 1,
    /// <summary>A removed section.</summary>
    Removed = 2,
    /// <summary>Section body changed.</summary>
    Content = 4,
    /// <summary>Heading text changed.</summary>
    Renamed = 8,
    /// <summary>Section changed sibling position or parent.</summary>
    Moved = 16,
    /// <summary>Heading level changed.</summary>
    Level = 32
}

/// <summary>Location of a section in one snapshot.</summary>
/// <param name="Index">Zero-based section index.</param>
/// <param name="Path">Heading path, with pointer-escaped segments. Paths can repeat.</param>
/// <param name="Title">Heading title.</param>
/// <param name="Level">Heading level, or zero for a preface or unheaded document.</param>
public sealed record MarkdownSectionLocation(int Index, string Path, string Title, int Level);

/// <summary>A section change. Matching by unique content can identify a possible rename.</summary>
/// <param name="Kind">Change flags.</param>
/// <param name="Before">Old location, if present.</param>
/// <param name="After">New location, if present.</param>
/// <param name="BeforeContent">Old normalized body when requested.</param>
/// <param name="AfterContent">New normalized body when requested.</param>
/// <param name="MatchedByContent">True when unique unchanged content was used to match a renamed section.</param>
public sealed record MarkdownSectionChange(MarkdownChangeKind Kind, MarkdownSectionLocation? Before,
    MarkdownSectionLocation? After, string? BeforeContent, string? AfterContent, bool MatchedByContent);

/// <summary>Settings for section comparison.</summary>
public sealed record MarkdownDiffOptions
{
    /// <summary>Include normalized section bodies in changes. Defaults to false.</summary>
    public bool IncludeContent { get; init; }

    /// <summary>Maximum number of section changes to return.</summary>
    public int MaxChanges { get; init; } = 1000;
}

/// <summary>Section changes and comparison coverage.</summary>
public sealed class MarkdownDiffResult
{
    internal MarkdownDiffResult(List<MarkdownSectionChange> changes, bool complete, bool sourceTextDiffers)
    {
        Changes = changes.AsReadOnly();
        IsComplete = complete;
        SourceTextDiffers = sourceTextDiffers;
    }

    /// <summary>Reported section changes.</summary>
    public IReadOnlyList<MarkdownSectionChange> Changes { get; }

    /// <summary>False when the change limit was exceeded.</summary>
    public bool IsComplete { get; }

    /// <summary>Whether the original text differs, including formatting normalized by the extractor.</summary>
    public bool SourceTextDiffers { get; }
}

/// <summary>Compares sections from the existing Markdown structure extractor.</summary>
public static class MarkdownDiff
{
    private sealed record Section(MarkdownSectionLocation Location, string Content, int Parent);

    /// <summary>Compares normalized section bodies and heading structure.</summary>
    public static MarkdownDiffResult Compare(string before, string after, MarkdownDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        options ??= new();
        if (options.MaxChanges < 0) throw new ArgumentOutOfRangeException(nameof(options));
        if (before == after) return new([], true, false);

        var a = Sections(before);
        var b = Sections(after);
        var matches = new Dictionary<int, int>();
        var used = new HashSet<int>();
        var contentMatches = new HashSet<int>();

        void Match(Func<Section, string> key, bool content = false)
        {
            var left = a.Where(s => !matches.ContainsKey(s.Location.Index))
                .GroupBy(key, StringComparer.Ordinal).Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single().Location.Index, StringComparer.Ordinal);
            var right = b.Where(s => !used.Contains(s.Location.Index))
                .GroupBy(key, StringComparer.Ordinal).Where(g => g.Count() == 1);
            foreach (var group in right)
            {
                if (group.Key.Length == 0 || !left.TryGetValue(group.Key, out int oldIndex)) continue;
                int newIndex = group.Single().Location.Index;
                matches.Add(oldIndex, newIndex);
                used.Add(newIndex);
                if (content) contentMatches.Add(oldIndex);
            }
        }

        Match(s => s.Location.Path);
        Match(s => s.Location.Title);
        Match(s => s.Content, content: true);

        var moved = new HashSet<int>();
        var siblings = new Dictionary<int, List<(int Old, int New)>>();
        foreach (var (oldIndex, newIndex) in matches)
        {
            int oldParent = a[oldIndex].Parent, newParent = b[newIndex].Parent;
            bool sameParent = oldParent < 0 ? newParent < 0 :
                matches.TryGetValue(oldParent, out int mappedParent) && mappedParent == newParent;
            if (!sameParent) { moved.Add(oldIndex); continue; }
            if (!siblings.TryGetValue(newParent, out var group)) siblings[newParent] = group = [];
            group.Add((oldIndex, newIndex));
        }
        foreach (var group in siblings.Values)
        {
            var ordered = group.OrderBy(p => p.New).ToArray();
            var retained = IncreasingSubsequence(ordered.Select(p => p.Old).ToArray());
            for (int i = 0; i < ordered.Length; i++)
                if (!retained.Contains(i)) moved.Add(ordered[i].Old);
        }

        var changes = new List<MarkdownSectionChange>();
        bool complete = true;
        void Add(MarkdownChangeKind kind, Section? oldSection, Section? newSection, bool inferred = false)
        {
            if (changes.Count >= options.MaxChanges) { complete = false; return; }
            changes.Add(new(kind, oldSection?.Location, newSection?.Location,
                options.IncludeContent ? oldSection?.Content : null,
                options.IncludeContent ? newSection?.Content : null, inferred));
        }

        for (int i = 0; i < a.Length && complete; i++)
        {
            if (!matches.TryGetValue(i, out int j)) { Add(MarkdownChangeKind.Removed, a[i], null); continue; }
            var kind = (MarkdownChangeKind)0;
            if (a[i].Content != b[j].Content) kind |= MarkdownChangeKind.Content;
            if (a[i].Location.Title != b[j].Location.Title) kind |= MarkdownChangeKind.Renamed;
            if (a[i].Location.Level != b[j].Location.Level) kind |= MarkdownChangeKind.Level;
            if (moved.Contains(i)) kind |= MarkdownChangeKind.Moved;
            if (kind != 0) Add(kind, a[i], b[j], contentMatches.Contains(i));
        }
        for (int j = 0; j < b.Length && complete; j++)
            if (!used.Contains(j)) Add(MarkdownChangeKind.Added, null, b[j]);
        return new(changes, complete, true);
    }

    private static Section[] Sections(string markdown)
    {
        var extracted = MarkdownStructureExtractor.ExtractSections(markdown);
        var result = new List<Section>();
        var stack = new List<int>();
        foreach (var section in extracted)
        {
            while (stack.Count > 0 && result[stack[^1]].Location.Level >= section.Level)
                stack.RemoveAt(stack.Count - 1);
            int parent = stack.Count == 0 ? -1 : stack[^1];
            string segment = section.Title.Replace("~", "~0").Replace("/", "~1");
            string path = (parent < 0 ? "" : result[parent].Location.Path) + "/" + segment;
            int index = result.Count;
            result.Add(new(new(index, path, section.Title, section.Level), section.Content, parent));
            if (section.Level > 0) stack.Add(index);
            else stack.Clear();
        }
        return result.ToArray();
    }

    // Return positions in one deterministic longest increasing subsequence.
    private static HashSet<int> IncreasingSubsequence(int[] values)
    {
        if (values.Length == 0) return [];
        var tails = new int[values.Length];
        var previous = new int[values.Length];
        int length = 0;
        for (int i = 0; i < values.Length; i++)
        {
            int low = 0, high = length;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (values[tails[mid]] < values[i]) low = mid + 1; else high = mid;
            }
            previous[i] = low == 0 ? -1 : tails[low - 1];
            tails[low] = i;
            if (low == length) length++;
        }
        var result = new HashSet<int>();
        for (int i = tails[length - 1]; i >= 0; i = previous[i]) result.Add(i);
        return result;
    }
}
