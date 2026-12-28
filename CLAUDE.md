# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

`Transformations` is a .NET extension-method library that replaces common utility boilerplate (type conversion, string/collection/date helpers, HTML sanitization, batching, resilience, diagnostics) with one-liner extension methods. It ships as a family of NuGet packages so consumers can take just the slice they need. Public API version is set centrally in `Directory.Build.props` (`<Version>`).

The git root is this directory, where `Transformations.sln` lives.

## Common commands

Run from the git root (where `Transformations.sln` lives).

```bash
dotnet build Transformations.sln                 # build all (multi-targets net8.0;net9.0;net10.0;net11.0)
dotnet test  Transformations.sln                 # run all test projects (NUnit 4); CI runs every test project

# run a single test project
dotnet test Transformations.Tests/Transformations.Tests.csproj

# run tests matching a name/filter
dotnet test Transformations.Tests/Transformations.Tests.csproj --filter "FullyQualifiedName~Pluralize"
dotnet test Transformations.Tests/Transformations.Tests.csproj --filter "TestCategory=..."

# pack all NuGet packages
pwsh ./repack-nuget.ps1

# regenerate the per-package README.md files from templates
pwsh ./zz_build_rich_readmes.ps1
```

Coverage / API-surface guard scripts (also useful in CI):
- `tools/verify-public-method-tests.ps1` — fails if a `public static` method in critical files (`BasicTypeConverter.cs`, `CollectionConvertor.cs`, `HolidayHelper.cs`) has no test referencing it by name.
- `tools/verify-coverage-thresholds.ps1` — enforces coverage floors.
- `scripts/public-api-untested-baseline.txt` — baseline of knowingly-untested public API.

## Project layout & architecture

The solution is split into layered packages with a strict dependency direction (each depends only on those to its left):

- **`Transformations.Core`** — foundation. Strings, collections, conversion (`BasicTypeConverter`, `BitConvertor`), dates/holidays, files, diagnostics (`.Trace()`), batching, resilience (`Resilience.Retry`). Has no external dependencies. **Keep Core free of ASP.NET Core** — that separation is the whole point of the package split.
- **`Transformations.Data`** — `DataRow`/`DataReader`/`DataTable`, SQL parameters, CSV export. Depends on Core. Only external dep is `Microsoft.Data.SqlClient`.
- **`Transformations.Web`** — HTTP, session, cookies, query strings, `SelectList` helpers. Adds the ASP.NET Core dependency.
- **`Transformations.Sql`** — `SqlTransientFaultDetector.IsTransient`: SQL Server transient-fault classification shared by the Dapper and EF packages. Depends on `Microsoft.Data.SqlClient`.
- **`Transformations.Dapper`** / **`Transformations.EntityFramework`** — resilient query / `SaveChanges` wrappers with transient SQL-fault detection (via `Transformations.Sql`).
- **`Transformations.Audio`** — PCM `float[]` audio: resamplers behind one interface, downmixing, levels/normalization, limiting, fades, PCM16 and WAV IO. Depends on NAudio. `Transformations.Audio.Fidelity` produces the fidelity reports; rejected resampler experiments are kept as `.cs.old` under `Resampler/Experimental/Rejected` (do not delete or rename them).
- **`Transformations`** — the all-in-one meta package that rolls up the above.
- **`Transformations.TextExtractor`** (`Transformations.Text.csproj`) — text extraction helpers.

### Source-generator / analyzer trio (these target `netstandard2.0`, not net8+)
- **`Transformations.Mapping`** — attribute definitions (`[MapTo<T>]`, `[MapProperty]`, `[IgnoreMap]`) for a **compile-time, zero-reflection, NativeAOT-ready** object mapper. No AutoMapper-style runtime reflection.
- **`Transformations.Mapping.Generator`** — the Roslyn source generator that emits `To{Target}()`/`From{Target}()` extension methods. Emits `TXMAP001` when target properties are unmapped.
- **`Transformations.Analyzers`** — Roslyn analyzer + code-fix that flags deprecated APIs (`TX0001`) and offers one-click migration. Backs the deprecation policy below.

Each package has its own `README.md`; the root `README.md` is the canonical feature catalogue. `Sanitation.md`, `Batching.md`, `MAPPING_GUIDE.md`, and `COOKBOOK.md` are the deep-dive docs.

### Deprecation policy
Renames go through a phased rollout controlled by `DeprecationErrorLevel` in `Directory.Build.props`: warning-only → escalate `CS0618`/`CS0612` to errors → remove. The analyzer surfaces these in-IDE. See `DEPRECATION_POLICY.md`. Don't hard-delete a public API — mark `[Obsolete]` and let the analyzer migrate callers.

## Conventions (from .github/copilot-instructions.md)

- **Tests:** logic-first coverage, standard NUnit `Assert.That` syntax, keep tests **synchronous** (no async), use `Assert.Throws<T>` for failure paths, and prefer high-density `[TestCase]`-driven tests. Test framework is NUnit 4 with FluentAssertions available.
- **No partial classes** — prefer distinct class names.
- When making substantial changes, justify each with its user-experience impact.

## Build settings worth knowing

`Directory.Build.props` applies solution-wide: `Nullable` enabled, .NET analyzers on with `EnforceCodeStyleInBuild`, XML docs generated, deterministic + embedded-symbol builds. `TreatWarningsAsErrors` is **false** except that deprecation warnings can be promoted via `DeprecationErrorLevel`.

## Max effort: a capacity limit, not a target

When any model is set to Max effort, that is a capacity limit, not a target to spend as many tokens as possible. Choose the approach that fits each task:

- **Find the best route first.** Before executing, work out the optimum way to accomplish the task, and weigh the options.
- **Straightforward tasks and tests:** take the simple, direct route. A plain command or a short edit is the right tool when it does the job.
- **Repetitive or bulk work:** where scripting cuts token use (many similar files, repeated checks, long output to condense), spot that first and script it.
- **Difficult tasks:** give them the care and attention they deserve, and verify the result (run it, read the output, check the edge cases) before reporting it.

Utility safety behavior is documented in Transformations.Core/README.md. Directory copies reject links within the tree and overlapping destinations. Bulk file failures retain all exceptions. Integer overflow returns the configured default.

Link validation and DateDiff modes are documented in Transformations.Core/README.md. Bootstrap links must be HTTP(S) or safe relative references. DateDiff defaults to completed intervals and can count SQL-style boundaries.

ZIP directory validation runs before archive opening and sniffing. Section chunk offsets use synthetic section text. Millisecond conversion now checks Int32 overflow.

The PCM16 WAV reader respects RIFF boundaries. Excel extraction skips dropped hidden rows when selecting headers.


## AFK and autonomous continuation

When the owner requests AFK or autonomous work, proactively suggest a recurring
local continuation nudge if it would help recover from a stalled session.
Use the requested cadence or suggest 30 minutes. Create it only with the
owner's authorization, and reuse an existing matching schedule when possible.

The nudge should carry this instruction

> Continue the authorized work from the current thread and handover. If already
> working, treat this as confirmation and avoid duplicating active work. Otherwise
> inspect live ownership, repository state and the plan, then carry the next
> meaningful verified improvement forward. Respect project instructions, preserve
> other work, record evidence and push authorized changes. If genuinely blocked,
> record the blocker and pursue another useful scoped opportunity. Never wait for
> the next nudge to work.

Keep the schedule cancellable. When the work is complete or the owner stops it,
remove or pause the schedule you created and report that change. Let later
check-ins handle pending CI without repeated polling. Respect approval boundaries,
resource limits and the project's review and merge rules.
