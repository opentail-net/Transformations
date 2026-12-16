# Transformations.Diff.Markdown

Compare Markdown sections using the existing Transformations.Text section extractor.

```csharp
using Transformations.Diff.Markdown;

var result = MarkdownDiff.Compare(oldMarkdown, newMarkdown);
foreach (var change in result.Changes)
    Console.WriteLine($"{change.Kind} {change.After?.Path ?? change.Before?.Path}");
```

Sections are matched by unique heading path, then unique title, then unique unchanged body. Body matching can infer a rename and is marked with `MatchedByContent`. Ambiguous sections are reported as additions and removals. Movement is based on parent changes or sibling order, with insertions and removals excluded from the order calculation.

The extractor normalizes line endings, trailing whitespace and repeated blank lines. Formatting changes, including Markdown hard breaks, can therefore be absent from section changes. Check `SourceTextDiffers` and use a raw text diff when exact formatting matters. `IsComplete` indicates whether the section change limit was reached. Bodies are omitted by default. No source files are modified.
