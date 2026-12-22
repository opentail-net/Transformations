using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;
using NUnit.Framework;
using Transformations.Dapper;

namespace Transformations.Dapper.Tests;

[TestFixture]
public class DapperWriteRetryBoundaryTests
{
    [Test]
    public void DefaultWrite_DoesNotRepeatAfterUnknownOutcome()
    {
        using var connection = new RecordingConnection(failures: 2);
        Assert.ThrowsAsync<TimeoutException>(() => connection.ExecuteWithRetryAsync(
            "INSERT", retryCount: 3, initialDelay: TimeSpan.Zero));
        Assert.That(connection.Attempts, Is.EqualTo(1));
    }

    [Test]
    public async Task ExplicitIdempotentWrite_RetriesOnlyApprovedTransientFailures()
    {
        using var connection = new RecordingConnection(failures: 2);
        int rows = await connection.ExecuteIdempotentWithRetryAsync(
            "UPDATE", ex => ex is TimeoutException, retryCount: 3, initialDelay: TimeSpan.Zero);
        Assert.That(rows, Is.EqualTo(1));
        Assert.That(connection.Attempts, Is.EqualTo(3));
    }

    [Test]
    public void RejectedRetry_DoesNotRepeat()
    {
        using var connection = new RecordingConnection(failures: 2);
        Assert.ThrowsAsync<TimeoutException>(() => connection.ExecuteIdempotentWithRetryAsync(
            "UPDATE", _ => false, retryCount: 3, initialDelay: TimeSpan.Zero));
        Assert.That(connection.Attempts, Is.EqualTo(1));
    }

    [Test]
    public void ExistingTransaction_ReadHelperDoesNotRetryCommand()
    {
        using var connection = new RecordingConnection(failures: 2);
        using var transaction = connection.BeginTransaction();
        Assert.ThrowsAsync<TimeoutException>(() => connection.ExecuteScalarWithRetryAsync<int>(
            "SELECT", transaction: transaction, retryCount: 3, initialDelay: TimeSpan.Zero));
        Assert.That(connection.Attempts, Is.EqualTo(1));
    }

    [TestCase("query")]
    [TestCase("single")]
    [TestCase("scalar")]
    [TestCase("idempotent")]
    public void AmbientTransaction_DoesNotRetryCommand(string operation)
    {
        using var scope = new System.Transactions.TransactionScope(System.Transactions.TransactionScopeAsyncFlowOption.Enabled);
        using var connection = new RecordingConnection(failures: 2);
        Assert.ThrowsAsync<TimeoutException>(() => operation switch
        {
            "query" => connection.QueryWithRetryAsync<int>("SELECT", initialDelay: TimeSpan.Zero),
            "single" => connection.QuerySingleOrDefaultWithRetryAsync<int>("SELECT", initialDelay: TimeSpan.Zero),
            "scalar" => connection.ExecuteScalarWithRetryAsync<int>("SELECT", initialDelay: TimeSpan.Zero),
            "idempotent" => connection.ExecuteIdempotentWithRetryAsync("UPDATE", _ => true, initialDelay: TimeSpan.Zero),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        });
        Assert.That(connection.Attempts, Is.EqualTo(1));
    }

    private sealed class RecordingConnection(int failures) : DbConnection
    {
        public int Attempts { get; private set; }
        [AllowNull]
        public override string ConnectionString { get; set; } = "";
        public override string Database => "test";
        public override string DataSource => "test";
        public override string ServerVersion => "1";
        public override ConnectionState State => ConnectionState.Open;
        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();
        public override void Close() { }
        public override void Open() { }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new RecordingTransaction(this);
        protected override DbCommand CreateDbCommand() => new RecordingCommand(this);
        public int Attempt()
        {
            Attempts++;
            if (Attempts <= failures) throw new TimeoutException("Acknowledgement lost");
            return 1;
        }
    }

    private sealed class RecordingTransaction(RecordingConnection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;
        protected override DbConnection DbConnection => connection;
        public override void Commit() { }
        public override void Rollback() { }
    }

    private sealed class RecordingCommand(RecordingConnection connection) : DbCommand
    {
        private readonly SqlCommand parameterOwner = new();
        [AllowNull]
        public override string CommandText { get; set; } = "";
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get; set; } = connection;
        protected override DbTransaction? DbTransaction { get; set; }
        protected override DbParameterCollection DbParameterCollection => parameterOwner.Parameters;
        protected override DbParameter CreateDbParameter() => new SqlParameter();
        public override void Cancel() { }
        public override void Prepare() { }
        public override int ExecuteNonQuery() => connection.Attempt();
        public override object ExecuteScalar() => connection.Attempt();
        public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken) => Task.FromResult(connection.Attempt());
        public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken) => Task.FromResult<object?>(connection.Attempt());
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            connection.Attempt();
            return new DataTable().CreateDataReader();
        }
    }
}
