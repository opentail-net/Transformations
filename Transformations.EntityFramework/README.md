# Transformations.EntityFramework

Resilient `SaveChanges`, structured audit extraction, and `IQueryable` CSV export for EF Core — without subclassing `DbContext` or adding custom interceptors.

[![NuGet](https://img.shields.io/nuget/v/Transformations.EntityFramework.svg)](https://nuget.org/packages/Transformations.EntityFramework)
[![.NET 8 | 9 | 10 | 11](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-blue)]()

## 📖 Overview

`Transformations.EntityFramework` equips any standard `DbContext` with resilient saves, structured audit extraction, and `IQueryable` CSV export — without subclassing `DbContext` or writing custom interceptors.

## 🚀 Why Transformations.EntityFramework?

EF Core is powerful, but two things require disproportionate effort: handling transient connectivity drops (Azure SQL throttling, network blips) and capturing exactly which properties changed before a save. The standard workarounds — custom execution strategies, `SaveChanges` overrides, manual ChangeTracker loops — mean boilerplate in every project. These extensions inject both capabilities as simple extension method calls on any existing `DbContext`.

## 📦 Install

```xml
<PackageReference Include="Transformations.EntityFramework" Version="{{Version}}" />
```

---

## 💡 What's Included

### Resilient SaveChanges

Verified saves use an explicit transaction and retry transient SQL faults. If commit confirmation
is lost, the callback checks durable state before the operation can be retried. Use a stable,
unique operation identifier and a separate context for verification.

```csharp
int rowsAffected = await context.SaveChangesWithRetryAsync(
    verifySucceeded: ct => verificationContext.Orders.AsNoTracking()
        .AnyAsync(order => order.OperationId == operationId, ct),
    retryCount: 4,
    initialDelay: TimeSpan.FromMilliseconds(250),
    cancellationToken: cancellationToken);
```

The callback must establish that the entire operation committed. An existing transaction must
be managed by its caller. The obsolete overloads without verification save once and never
retry, even when retry settings are supplied. A failed save can have an unknown outcome.
### ChangeTracker Audit Extraction

Captures structured `AuditEntry` records from EF Core's `ChangeTracker` **before** calling `SaveChanges`. After save, entity states are reset — so capture first.

```csharp
// Capture all pending Added/Modified/Deleted changes
var audit = context.GetAuditEntries();

// Or filter to a specific state
var modified = context.GetAuditEntries(EntityState.Modified);

await context.SaveChangesAsync();

foreach (var entry in modified)
{
    logger.LogInformation("{Entity} [{Key}] — {Prop}: {Old} → {New}",
        entry.EntityType,
        entry.KeyValues,
        entry.PropertyName,
        entry.OriginalValue,
        entry.CurrentValue);
}
```

`AuditEntry` properties: `EntityType`, `State`, `PropertyName`, `OriginalValue`, `CurrentValue`, `KeyValues`, `TimestampUtc`.

### IQueryable → CSV Export

`ToCsvAsync` writes RFC 4180 CSV for objects (entities, records, or anonymous projections): a header row of the public readable
scalar properties, then one record per row. Records end with `\r\n`. A field containing a comma, a quote or a line break is
quoted, with embedded quotes doubled. Null values are empty fields. Nested objects and collections are not written.

```csharp
string csv = await context.Users
    .Where(u => u.IsActive)
    .Select(u => new { u.Id, u.Name, u.Email })
    .ToCsvAsync();
// Id,Name,Email
// 1,"Smith, Jo",jo@example.test
```

A scalar element type, such as `string` or `int`, has no column names, so `ToCsvAsync` throws `ArgumentException` for it. Use
`ToJoinedStringAsync` instead. It joins each element's `ToString()` with a separator. It writes no header and does not quote, so a
value that contains the separator is not escaped.

```csharp
string emails = await context.Users
    .Select(u => u.Email)
    .ToJoinedStringAsync();            // comma-separated

string names = await context.Users
    .Select(u => u.Name)
    .ToJoinedStringAsync(';');         // custom separator
```

The old `ToCsvAsync(separator)` overload is obsolete. It forwards to `ToJoinedStringAsync`.

---

## 🛠 API Reference

| Class | Purpose | Key Members |
|-------|---------|-------------|
| `DbContextResilienceExtensions` | Resilient saves | `SaveChangesWithRetryAsync(verifySucceeded, retryCount, initialDelay, ct)` |
| `ChangeTrackerAuditExtensions` | Audit capture | `GetAuditEntries()`, `GetAuditEntries(EntityState)` |
| `QueryableCsvExtensions` | CSV export | `ToCsvAsync<T>(ct)` (RFC 4180, objects only), `ToJoinedStringAsync<T>(ct)`, `ToJoinedStringAsync<T>(separator, ct)` |
| `AuditEntry` | Audit record | `EntityType`, `State`, `PropertyName`, `OriginalValue`, `CurrentValue`, `KeyValues`, `TimestampUtc` |

---

## 📦 Dependencies

- `Transformations.Core`
- `Microsoft.EntityFrameworkCore`

---

## License

[PolyForm Strict 1.0.0](https://github.com/opentail-net/Transformations/blob/main/LICENSE.md) — Copyright © 2026 [opentail.net](https://opentail.net)
