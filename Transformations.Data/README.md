# Transformations.Data

Typed, null-safe extensions for ADO.NET `DataRow`, `IDataReader`, and `SqlParameter` — eliminating boilerplate DBNull checks and manual parameter wiring in data-access layers.

[![NuGet](https://img.shields.io/nuget/v/Transformations.Data.svg)](https://nuget.org/packages/Transformations.Data)
[![.NET 8 | 9 | 10 | 11](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-blue)]()

## 📖 Overview

`Transformations.Data` wraps the harsh edges of raw ADO.NET — `DataRow`, `IDataReader`, and `SqlParameter` — with typed, null-safe extension methods. It's the layer that makes high-performance ETL pipelines, reporting queries, and bulk operations clean to write.

## 🚀 Why Transformations.Data?

Despite the rise of ORMs, enterprise architectures regularly drop down to raw ADO.NET for bulk inserts, stored-procedure calls, and reporting pipelines. The problem is that `DBNull.Value`, boxing cast errors, and manual `SqlParameter` wiring pollute every data-access method. `Transformations.Data` introduces defensive typed getters and a fluent parameter API that eliminates this boilerplate entirely.

## 📦 Install

```xml
<PackageReference Include="Transformations.Data" Version="{{Version}}" />
```

---

## 💡 What's Included

### Safe DataRow Extraction

Eliminates `DBNull.Value` checks, boxing cast errors, and index-out-of-range exceptions. The typed getters take an explicit type. Where a default is given, it is returned for a missing column; a NULL value is handled as described in the table below.

```csharp
foreach (DataRow row in dataTable.Rows)
{
    // Returns 0 when the column is missing. A NULL "Age" returns null.
    int?    age  = row.GetValue<int>("Age", 0);
    // Returns "Unknown" for a NULL or missing name.
    string  name = row.GetStringValue("FullName") ?? "Unknown";
    // Without a default, a NULL or missing "TenantId" returns default(Guid).
    Guid    id   = row.GetValue<Guid>("TenantId");
}

// Check column/row presence before reading
if (row.HasColumns("LastLogin") && !row.IsNumericValue("Status"))
    Process(row);
```

### NULL and missing-column behaviour

| Call | NULL value | Missing column |
|---|---|---|
| `DataRow.GetValue<T>(column)` | `default(T)` | `default(T)` |
| `DataRow.GetValue<T>(column, defaultValue)` | `null` | `defaultValue` |
| `IDataReader.GetValue<T>(column)` | `default(T)` | `default(T)` |
| `IDataReader.GetValue(column, defaultValue)` | the `DBNull` object | `defaultValue` |

A default applies only to a missing column, not to NULL. To substitute a value for NULL, use `??` on the result.

### IDataReader Extensions

Type-safe column extraction directly on streaming readers:

```csharp
using var reader = await command.ExecuteReaderAsync();
while (await reader.ReadAsync())
{
    Guid    tenantId = reader.GetValue<Guid>("TenantId");
    // NULL returns default(string), which is null. Substitute with ??.
    string  email    = reader.GetValue<string>("Email") ?? string.Empty;
}
```

### SqlParameter Construction

Fluent extension methods for building `SqlParameter` instances from any .NET type, with explicit `SqlDbType` control. Covers all primitives, nullable variants, `DataTable` (TVP), `XDocument`, and `byte[]`.

```csharp
// Value → SqlParameter
SqlParameter p1 = userId.ToSqlParameter("@UserId");
SqlParameter p2 = createdAt.ToSqlParameter("@CreatedAt", SqlDbType.DateTime2);
SqlParameter p3 = xmlDoc.ToSqlParameter("@Payload");

// Build a parameter list fluently
var cmd = new SqlCommand("EXEC sp_UpsertUser", conn);
cmd.Parameters.Add(userId,    "@UserId",    SqlDbType.Int);
cmd.Parameters.Add(email,     "@Email",     50, SqlDbType.VarChar);
cmd.Parameters.Add(tvpTable,  "@UserList",  typeName: "dbo.UserTableType");

// Chain setters on an existing parameter
existingParam
    .SetDirection(ParameterDirection.Output)
    .SetSqlDbType(SqlDbType.Int)
    .SetSize(4);
```

### CSV Generation from Collections and DataTables

```csharp
// From IEnumerable<T>
string csv = people.ToCsv();
string tsv = people.ToCsv(separator: '\t', qualifier: '"');

// From DataTable
string csv = dataTable.ToCsv();
```

---

## 🛠 API Reference

| Class | Purpose | Key Members |
|-------|---------|-------------|
| `DataRowConverter` | Safe `DataRow` access | `GetValue<T>`, `TryGetValue<T>`, `GetStringValue`, `HasRows`, `HasColumns`, `IsNumericValue` |
| `DataReaderHelper` | `IDataReader` typed access | `GetValue<T>(column)`, `GetValue(column, defaultValue)`, `TryGetValue<T>` |
| `SqlHelper` | `SqlParameter` builders | `ToSqlParameter` (20+ type overloads), `ToSqlParameterList`, `ToParameterArray`, `SetDirection`, `SetSqlDbType`, `SetValue`, `SetSize`, `ValidateParameters` |
| `CsvHelper` | CSV generation | `ToCsv` — `IEnumerable<T>` or `DataTable`, configurable separator and text qualifier |

---

## 📦 Dependencies

- `Transformations.Core`
- `Microsoft.Data.SqlClient`

---

## License

[PolyForm Strict 1.0.0](https://github.com/opentail-net/Transformations/blob/main/LICENSE.md) — Copyright © 2026 [opentail.net](https://opentail.net)


### Nullable columns and unsigned parameters

`DataTable.ConvertToList<T>()` skips database nulls when testing conversions and maps
non-null values in subsequent rows. Unsigned SQL parameter defaults are `Int` for
`ushort`, `BigInt` for `uint`, and `Decimal(20,0)` for `ulong`.

Character and single-precision floating-point defaults are `NChar(1)` and `Real`.
