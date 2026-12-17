# Transformations.Core

The dependency-free foundation of the Transformations ecosystem — safe type conversion, string manipulation, date arithmetic, collections, file utilities, batching, resilience, and diagnostics.

[![NuGet](https://img.shields.io/nuget/v/Transformations.Core.svg)](https://nuget.org/packages/Transformations.Core)
[![.NET 8 | 9 | 10](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010-blue)]()

## 📖 Overview

`Transformations.Core` is the dependency-free foundation of the Transformations ecosystem. Rather than scattering repetitive helper methods across your codebase, it aggregates hardened, production-ready tools for the infrastructural tasks every .NET project ends up writing from scratch.

## 🚀 Why Transformations.Core?

When building modern .NET services you inevitably need safe type conversion with fallbacks, resilient retry logic, fast collection handling, and readable time formatting — without pulling in ASP.NET Core or an ORM. `Transformations.Core` covers all of this in a single zero-dependency package targeting .NET 8, 9, and 10. Hot-path operations use `Span<T>` and modern BCL APIs for a near-zero allocation profile.

## 📦 Install

```xml
<PackageReference Include="Transformations.Core" Version="{{Version}}" />
```

**Zero external NuGet dependencies.** Safe for console apps, background services, and libraries where you can't afford an ASP.NET Core pull-in.

---

## 💡 What's Included

### Safe Type Conversion

Drop `TryParse` cascades. `ConvertTo<T>` covers every primitive, `bool`, `char`, `string`, `DateTime`, `Guid`, and all nullable variants — with explicit fallbacks rather than exceptions.

```csharp
int value  = "42".ConvertTo<int>();          // 42
int safe   = "nope".ConvertTo<int>(-1);      // -1
bool flag  = "yes".ConvertTo<bool>();        // true
Guid id    = guidString.ConvertTo<Guid>();
```

### String Utilities

```csharp
"Hello World".GetInitials();                 // "HW"
"test".Repeat(3);                            // "testtesttest"
"<b>Hello</b>".StripHtml();                  // "Hello"
"hello world".WordCount();                   // 2
"HelloWorld".SplitCamelCase();               // "Hello World"

// HTML sanitization
string safe = rawHtml.SanitizeHtml(HtmlSanitizationPolicy.PermitLinks);
string preview = rawHtml.TruncateSemantic(140);

// Pluralization — regex-based, handles irregular nouns
"child".Pluralize(3);                        // "children"
"person".Pluralize(5);                       // "people"
"Box".Pluralize(2);                          // "Boxes"
```

Three sanitization policies: `StripAll`, `PermitInlineFormatting` (b/i/u/em/strong), `PermitLinks`. Script blocks, `on*` event attributes, and `javascript:` hrefs are always stripped.

### Date & Time

```csharp
DateTime.Now.IsWeekend();
DateTime.Now.IsToday();
someDate.CalculateAge();                     // age in years
someDate.FirstOfMonth();
someDate.LastOfMonth();
someDate.AddSafely(TimeSpan.FromDays(30));   // null-safe

// UK & US public holidays
int year = 2025;
HolidayHelper.GetEasterSunday(year);
year.GetEnglishBankHolidays();
year.GetThanksgivingDay();

// Readable time spans
TimeSpan.FromHours(2.5).ToReadableTimeString(TimeFormat.VerboseTime);
// "2 hours 30 minutes"
```

### Collections

```csharp
list.IsNullOrEmpty();
list.HasItems();
list.AddUnique(item);                        // no-op if already present
list.ContainsIgnoreCase("value");

// CSV generation
var csv = items.ToCsv(separator: ',', qualifier: '"');
```

### Batch Processing

Low-allocation, `Span<T>`-based operations for hot paths:

```csharp
// Bulk convert with per-item fallback
var ints = BatchTransformations.BatchConvert(
    new object?[] { "1", "bad", 3 }, defaultValue: -1).ToList();

// In-place transform — zero allocation
string?[] lines = { "<b>alpha</b>", "<i>beta</i>" };
BatchTransformations.BatchTransformInPlace(lines.AsSpan(),
    BatchTransformations.BatchStringTransformation.StripHtml);
```

### Resilience

Sync and async retry with exponential backoff, jitter, and per-retry callbacks:

```csharp
// Retry up to 5 times; double the delay each attempt; add ±25% jitter
var result = await Resilience.RetryAsync(
    async () => await FetchAsync(),
    retryCount: 5,
    initialDelay: TimeSpan.FromMilliseconds(200),
    jitterFactor: 0.25,
    retryOnExceptions: null,
    failFastExceptions: null,
    onRetryAsync: context =>
    {
        Console.WriteLine($"Retry {context.AttemptNumber} in {context.DelayBeforeNextAttempt.TotalMilliseconds}ms");
        return Task.CompletedTask;
    });

// Filter by exception type — fail-fast on unrecoverable errors
var parsed = await Resilience.RetryAsync(
    () => ParseDataAsync(),
    retryCount: 3,
    initialDelay: TimeSpan.FromMilliseconds(200),
    shouldRetry: ex => ex is TimeoutException);
```

### Diagnostics

```csharp
// Chainable trace — compiles away when IsTraceEnabled is false
DiagnosticExtensions.IsTraceEnabled = true;
var result = ProcessItem(id).Trace("processed item");

// Process metrics (CPU, memory, threads, optional GPU/VRAM)
var metrics = DiagnosticsProbe.GetProcessMetrics(includeGpu: true);
// metrics.CpuPercent, .WorkingSetMb, .ThreadCount, .GpuPercent, .VramUsedMb
```

### Shallow Object Delta

Detect exactly which properties changed between two object instances. Properties decorated with `[SkipDelta]` are excluded.

```csharp
var original = new User { Id = 1, Role = "Admin", Name = "Alice" };
var updated  = new User { Id = 1, Role = "User",  Name = "Alice" };

var delta = ObjectDelta.Compare(original, updated);
// delta[0]: PropertyName="Role", OldValue="Admin", NewValue="User"
```

### Enum & Comparison Utilities

```csharp
MyStatus.Active.GetEnumDescription();        // reads [Description] attribute
"Active".ToEnum<MyStatus>();                 // case-insensitive parse

5.IsBetweenInclusive(1, 10);                 // true
5.BetweenExclusive(1, 10);                   // true (1 < 5 < 10)

// Semantic comparisons
"+1 (555) 111-2222".IsSemanticMatch("15551112222", SemanticType.PhoneNumber); // true
```

### File, Directory & Stream

```csharp
fileInfo.Rename("newname.txt");
dirInfo.FindFileRecursive("*.config");
dirInfo.CopyTo(destination, overwrite: true);

stream.ReadAllBytes();
stream.ForEachLine(line => Process(line));
stream.CopyToWithProgress(dest, progress => Console.Write($"\r{progress}%"));
```

---

## 🛠 API Reference

| Class | Purpose |
|-------|---------|
| `BasicTypeConverter` | `ConvertTo<T>`, `TryConvertTo<T>`, typed `ToInt`/`ToGuid`/… |
| `BitConvertor` | Byte ↔ primitive round-trip (`ConvertBitsToInt`, `GetBytes`) |
| `StringHelper` | `StripHtml`, `GetInitials`, `Repeat`, `WordCount`, `Truncate`, `SplitCamelCase` |
| `AdditionalStringHelper` | `SanitizeHtml`, `TruncateSemantic`, `HtmlEncode/Decode`, `UrlEncode/Decode`, `ToBase64String` |
| `StringPluralizationExtensions` | `Pluralize` — English irregular + suffix rules |
| `DateHelper` | `IsToday`, `CalculateAge`, `DateDiff`, `FirstOfMonth`, `LastOfMonth`, `SetTime` |
| `TimeSpanHelper` | `ToReadableTimeString` (6 formats), `TimeSinceDate` |
| `HolidayHelper` | UK/US public holidays — `GetEasterSunday`, `GetEnglishBankHolidays`, `GetThanksgivingDay` |
| `ArrayHelper` | `BlockCopy`, `CombineArrays`, `PrependItem`, `ClearAll` |
| `CollectionHelper` | `IsNullOrEmpty`, `HasItems`, `AddUnique`, `ContainsIgnoreCase` |
| `BatchTransformations` | `BatchConvert`, `BatchTransformInPlace` — `Span<T>`-based, zero allocation |
| `Resilience` | `Retry`, `RetryAsync` — backoff, jitter, exception filter, per-retry callback |
| `ObjectDelta` | `Compare<T>` — shallow property diff, `[SkipDelta]` opt-out |
| `DiagnosticsProbe` | `GetProcessMetrics` — CPU/memory/threads/GPU |
| `DiagnosticExtensions` | `Trace<T>` — chainable, zero-cost when disabled |
| `SemanticStringComparer` | `IsSemanticMatch` — phone numbers, emails |
| `EnumHelper` | `GetEnumDescription`, `ToEnum<T>` |
| `FileInfoHelper` | `Rename`, `ChangeExtension`, `CopyTo`, `Delete` |
| `DirectoryInfoHelper` | `CopyTo`, `FindFileRecursive`, `GetFiles` (multi-pattern) |
| `StreamHelper` | `ReadAllBytes`, `ReadToEnd`, `CopyToMemory`, `GetReader` |
| `StreamExtensions` | `ForEachLine`, `CopyToWithProgress` |
| `MeasurementExtensions` | `ToSizeString` (bytes → KB/MB/GB), `ToShortElapsedString` |

---

## License

[PolyForm Strict 1.0.0](https://github.com/opentail-net/Transformations/blob/main/LICENSE.md) — Copyright © 2026 [opentail.net](https://opentail.net)

## Research evidence helpers (internal library use)

Deterministic helpers for research/data work; not MCP tools and no attention-tax surface:

- `ProvenanceManifest.Create/CreateText` — content SHA-256, source, retrieved UTC, known-from,
  definition version, row count, schema hash and manifest hash. Unknown stays null, never zero.
- `DenominatorCounter.Count` — entrants × horizons × splits from declared names; undeclared
  sensitivities are flagged as uncounted rather than hidden.
- `PointInTimeGuard.Evaluate` — known-from from announcement/filing evidence, filing lag,
  period-end is never knowledge, and restatements require a known vintage.

```csharp
var manifest = ProvenanceManifest.CreateText(csv, source: "fixture", rowCount: null,
    schemaColumns: new[] { "ticker", "close" });
var denominator = DenominatorCounter.Count(new[] { "a", "b" }, new[] { "5d", "20d" }, new[] { "all" });
var guard = PointInTimeGuard.Evaluate(decisionDate,
    new PointInTimeFact(PeriodEnd: periodEnd, FiledOn: filedOn));
```

New manifests use fingerprint version 2 with length-prefixed UTF-8 fields and explicit nulls. Older manifests default to version 1. Recompute fingerprints from source data before comparing across versions; the content SHA-256 is unchanged.

Packet quote verification lives in MiCroPup Contracts (`PacketQuoteVerifier`), because packets are
an OpenTail colleague/Stingray concern rather than a general Transformations concern.

The test project currently targets .NET 8, 9 and 10. .NET 11 is paused until the CI SDK matrix is re-enabled.

### Utility safety changes

Directory copies resolve the source and destination before checking for overlapping paths.
Links within the copied tree are rejected. Overlapping file patterns return each path once.
Bulk copy, move and delete failures throw an `AggregateException` containing every failure.
Synchronous retries propagate cancellation immediately.

Integer conversions return the configured default on overflow. Month helpers reject invalid
weekdays. Semantic truncation counts recognized HTML references as one character and treats
unrecognized ampersands as text.
### Link and date behavior

Bootstrap option lists accept HTTP and HTTPS URLs and relative paths, queries or fragments.
They omit unsafe schemes, network-path references, backslashes and whitespace. Values are
HTML-encoded after validation. Encode spaces in URLs before passing them in.

Duration formatting prefixes negative values with a minus sign. DateDiff defaults to
completed intervals, truncating toward zero. Passing false counts calendar boundaries
as in SQL Server, with Sunday as the week boundary. DayOfYear and Weekday count days.
Calendar intervals use Gregorian dates and clamp to the last day of shorter months in completed mode.
DateTime values are treated as wall-clock times.
Collection string joins preserve empty elements and skip nulls.

GetMilliseconds throws on Int32 overflow. Use GetMillisecondsLong for the full range of signed Int32 interval lengths.


### Guid strings and URL segments

Use `guid.ConvertTo()` or `nullableGuid.ConvertTo()` to obtain an uppercase string.
The generic Guid overloads are obsolete and retain their previous behavior.
`AppendUrlSegment` appends to the path while preserving the base URL's query and fragment. Pass unescaped path components; reserved characters are percent-encoded.
Dot components (`.` and `..`) are rejected, including in slash-separated input.

`FindFileRecursive` skips directory links and other reparse points, including when the search root is a link.

`CopyToMemory` copies from the current stream position and limits eager capacity allocation.
