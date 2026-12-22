# Transformations.Dapper

Resilient Dapper query wrappers with built-in transient SQL fault detection — wrappers for standard Dapper methods that automatically retry on deadlocks, timeouts, and Azure SQL throttling.

[![NuGet](https://img.shields.io/nuget/v/Transformations.Dapper.svg)](https://nuget.org/packages/Transformations.Dapper)
[![.NET 8 | 9 | 10 | 11](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-blue)]()

## 📖 Overview

`Transformations.Dapper` brings the hardened retry semantics of `Transformations.Core` directly into your Dapper workflows. Cloud databases regularly drop connections or trigger transient deadlocks — this library automatically identifies retriable SQL error codes and re-executes queries transparently.

## 🚀 Why Transformations.Dapper?

Instead of manually catching `SqlException` and writing retry loops everywhere, you swap `connection.QueryAsync` for `connection.QueryWithRetryAsync`. The built-in transient fault detector handles the backoff strategy. The result is database code that's both cleaner and more resilient — with no extra ceremony.

## 📦 Install

```xml
<PackageReference Include="Transformations.Dapper" Version="{{Version}}" />
```

---

## 💡 What's Included

### Resilient Async Queries

Swap `connection.QueryAsync` for `connection.QueryWithRetryAsync`. Transient SQL faults are detected automatically and retried with exponential backoff.

```csharp
// 3 retries, 500ms initial delay — doubles each attempt
var users = await connection.QueryWithRetryAsync<User>(
    "SELECT * FROM Users WHERE Status = @Status",
    new { Status = UserStatus.Active },
    retryCount: 3,
    initialDelay: TimeSpan.FromMilliseconds(500));

// Single row — returns null rather than throwing on no result
var user = await connection.QuerySingleOrDefaultWithRetryAsync<User>(
    "SELECT * FROM Users WHERE Id = @Id",
    new { Id = userId });

// Execute once (INSERT/UPDATE/DELETE), then read a scalar
int affected = await connection.ExecuteWithRetryAsync(
    "DELETE FROM Sessions WHERE ExpiredAt < @Now", new { Now = DateTime.UtcNow });

int count = await connection.ExecuteScalarWithRetryAsync<int>(
    "SELECT COUNT(*) FROM Users WHERE Active = 1");
```

`ExecuteWithRetryAsync` executes once, including when retry settings are supplied. Its existing
signature remains available for compatibility. A lost acknowledgement can leave a write's outcome
unknown. Use `ExecuteIdempotentWithRetryAsync` only when the operation is safe to repeat, and
supply a predicate that approves the transient errors you want retried.

```csharp
int affected = await connection.ExecuteIdempotentWithRetryAsync(
    "UPDATE Sessions SET IsExpired = 1 WHERE Id = @Id",
    shouldRetry: ex => ex is Microsoft.Data.SqlClient.SqlException { Number: 1205 },
    param: new { Id = sessionId });
```

Use the idempotent helper only if repeated execution has no additional business effects.
Read helpers assume read-only commands. When an explicit or ambient transaction is present, helpers execute once.
An ambient `TransactionScope` also suppresses retries for explicitly idempotent writes. Retry an entire transaction
with a fresh transaction in caller code.

### Transient Fault Detection

`SqlTransientFaultDetector.IsTransient` classifies SQL Server errors that may be transient, and `TimeoutException`. It lives in
the `Transformations.Sql` package, which this package depends on, so import that namespace. The SQL Server error numbers are:

| Group | Error numbers |
|---|---|
| Connection and timeouts | -2 (client timeout), 53 (cannot open a connection), 121 (semaphore timeout), 64 (connection dropped after it was established), 233 (connection initialisation), 921 (database not yet recovered), 17197 (login timeout), 14355 (busy service) |
| Locks and memory | 1205 (deadlock victim), 1222 (lock request timeout), 1807 (exclusive lock on database), 8628 and 8645 (memory grant or resource timeout) |
| Transport | 10053, 10054, 10060 (network errors while sending or receiving) |
| Azure SQL throttling and availability | 10928, 10929, 10936, 40143, 40197, 40501, 40540, 40613, 49918, 49919, 49920 |
| In-memory OLTP | 41301, 41302, 41305, 41325, 41839 |

`GetTransientErrorNumbers()` returns the same set. A test pins that set, so changing the codes means updating the test and this table together. SQLite and other providers have no entries here, so their busy errors are not retried by these wrappers. Use it in your own catch blocks:

```csharp
using Transformations.Sql;

catch (SqlException ex) when (SqlTransientFaultDetector.IsTransient(ex))
{
    logger.LogWarning(ex, "Transient SQL fault on attempt {Attempt}", attempt);
}
```

#### Migrating from `Transformations.Dapper.SqlTransientFaultDetector`

Earlier 3.x releases had the detector in this package's namespace. It is now `[Obsolete]` and forwards to
`Transformations.Sql.SqlTransientFaultDetector`. The compiler reports CS0618 with that replacement. The forwarder will be
removed in the next major version.

Change the `using` and keep the calls as they are:

```csharp
// Before
using Transformations.Dapper;

// After
using Transformations.Sql;
```

If your file also imports `Transformations.Dapper` for the extension methods, the unqualified name is ambiguous (CS0104).
Qualify the call instead:

```csharp
catch (SqlException ex) when (Transformations.Sql.SqlTransientFaultDetector.IsTransient(ex))
```

### SqlParameter Bridge

Converts anonymous or POCO objects to `SqlParameter[]` — useful when bridging legacy `SqlCommand` code or when you need explicit `SqlDbType` control that Dapper's anonymous parameters don't offer.

```csharp
// From an anonymous object
IReadOnlyList<SqlParameter> sqlParams = SqlParameterBridge.ToSqlParameters(
    new { UserId = 42, Name = "Alice" });

// With explicit SqlDbType overrides
IReadOnlyList<SqlParameter> sqlParams = SqlParameterBridge.ToSqlParameters(
    new { UserId = 42, Bio = longText },
    new Dictionary<string, SqlDbType>
    {
        ["Bio"] = SqlDbType.NVarChar
    });

// NativeAOT / trimmer-safe generic overload
IReadOnlyList<SqlParameter> sqlParams = SqlParameterBridge.ToSqlParameters<MyParams>(myParams);
```

---

## 🛠 API Reference

| Class | Purpose | Key Members |
|-------|---------|-------------|
| `DapperResilienceExtensions` | Retry-wrapped Dapper | `QueryWithRetryAsync<T>`, `QuerySingleOrDefaultWithRetryAsync<T>`, `ExecuteWithRetryAsync`, `ExecuteIdempotentWithRetryAsync`, `ExecuteScalarWithRetryAsync<T>` |
| `SqlTransientFaultDetector` (in `Transformations.Sql`) | SQL error classification | `IsTransient(Exception)`, `GetTransientErrorNumbers()` |
| `SqlParameterBridge` | Object → `SqlParameter[]` | `ToSqlParameters(object)`, `ToSqlParameters(object, typeMappings)`, `ToSqlParameters<T>(T)` |

---

## 📦 Dependencies

- `Transformations.Core`
- `Dapper`
- `Microsoft.Data.SqlClient`

---

## License

[PolyForm Strict 1.0.0](https://github.com/opentail-net/Transformations/blob/main/LICENSE.md) — Copyright © 2026 [opentail.net](https://opentail.net)
