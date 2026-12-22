using System.Data;
using global::Dapper;
using Transformations;

namespace Transformations.Dapper
{
    /// <summary>
    /// Dapper extension methods with built-in transient fault retry via <see cref="Resilience.RetryAsync{T}(Func{Task{T}}, int, TimeSpan, CancellationToken)"/>.
    /// </summary>
    public static class DapperResilienceExtensions
    {
        /// <summary>
        /// Default retry count when not specified.
        /// </summary>
        public const int DefaultRetryCount = 3;

        /// <summary>
        /// Default initial delay when not specified.
        /// </summary>
        public static readonly TimeSpan DefaultInitialDelay = TimeSpan.FromMilliseconds(200);

        /// <summary>
        /// Executes a query with automatic retry on transient SQL faults.
        /// </summary>
        /// <remarks>Use only for read-only commands. Stored procedures may write data and must
        /// be safe to repeat before using these helpers. Retry transactions as complete units.</remarks>
        /// <typeparam name="T">The result element type.</typeparam>
        /// <param name="connection">The database connection.</param>
        /// <param name="sql">The SQL query.</param>
        /// <param name="param">The query parameters.</param>
        /// <param name="transaction">The transaction to use.</param>
        /// <param name="commandTimeout">Command timeout in seconds.</param>
        /// <param name="commandType">The command type.</param>
        /// <param name="retryCount">Number of retries after the initial attempt.</param>
        /// <param name="initialDelay">Initial delay before first retry (doubles each retry).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The query results.</returns>
        public static Task<IEnumerable<T>> QueryWithRetryAsync<T>(
            this IDbConnection connection,
            string sql,
            object? param = null,
            IDbTransaction? transaction = null,
            int? commandTimeout = null,
            CommandType? commandType = null,
            int retryCount = DefaultRetryCount,
            TimeSpan? initialDelay = null,
            CancellationToken cancellationToken = default)
        {
            return Resilience.RetryAsync(
                operation: () =>
                {
                    var command = new CommandDefinition(sql, param, transaction, commandTimeout, commandType, cancellationToken: cancellationToken);
                    return connection.QueryAsync<T>(command);
                },
                retryCount: TransactionRetryCount(retryCount, transaction),
                initialDelay: initialDelay ?? DefaultInitialDelay,
                shouldRetry: Transformations.Sql.SqlTransientFaultDetector.IsTransient,
                cancellationToken: cancellationToken);
        }

        /// <summary>
        /// Executes a single-result query with automatic retry on transient SQL faults.
        /// </summary>
        /// <remarks>Use only for read-only commands. Stored procedures may write data and must
        /// be safe to repeat before using these helpers. Retry transactions as complete units.</remarks>
        /// <typeparam name="T">The result type.</typeparam>
        /// <param name="connection">The database connection.</param>
        /// <param name="sql">The SQL query.</param>
        /// <param name="param">The query parameters.</param>
        /// <param name="transaction">The transaction to use.</param>
        /// <param name="commandTimeout">Command timeout in seconds.</param>
        /// <param name="commandType">The command type.</param>
        /// <param name="retryCount">Number of retries after the initial attempt.</param>
        /// <param name="initialDelay">Initial delay before first retry (doubles each retry).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The single result, or default if not found.</returns>
        public static Task<T?> QuerySingleOrDefaultWithRetryAsync<T>(
            this IDbConnection connection,
            string sql,
            object? param = null,
            IDbTransaction? transaction = null,
            int? commandTimeout = null,
            CommandType? commandType = null,
            int retryCount = DefaultRetryCount,
            TimeSpan? initialDelay = null,
            CancellationToken cancellationToken = default)
        {
            return Resilience.RetryAsync(
                operation: () =>
                {
                    var command = new CommandDefinition(sql, param, transaction, commandTimeout, commandType, cancellationToken: cancellationToken);
                    return connection.QuerySingleOrDefaultAsync<T?>(command);
                },
                retryCount: TransactionRetryCount(retryCount, transaction),
                initialDelay: initialDelay ?? DefaultInitialDelay,
                shouldRetry: Transformations.Sql.SqlTransientFaultDetector.IsTransient,
                cancellationToken: cancellationToken);
        }

        /// <summary>
        /// Executes a non-query command once. Retry settings are retained for binary compatibility.
        /// Use ExecuteIdempotentWithRetryAsync only when repeating the operation is safe.
        /// </summary>
        public static async Task<int> ExecuteWithRetryAsync(
            this IDbConnection connection,
            string sql,
            object? param = null,
            IDbTransaction? transaction = null,
            int? commandTimeout = null,
            CommandType? commandType = null,
            int retryCount = DefaultRetryCount,
            TimeSpan? initialDelay = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var command = new CommandDefinition(sql, param, transaction, commandTimeout, commandType, cancellationToken: cancellationToken);
            return await connection.ExecuteAsync(command).ConfigureAwait(false);
        }

        /// <summary>
        /// Retries an explicitly idempotent command on transient failures approved by the caller.
        /// The caller must ensure that a lost acknowledgement cannot cause duplicate effects.
        /// Retry transactions as complete units outside this method.
        /// </summary>
        public static Task<int> ExecuteIdempotentWithRetryAsync(
            this IDbConnection connection,
            string sql,
            Func<Exception, bool> shouldRetry,
            object? param = null,
            int? commandTimeout = null,
            CommandType? commandType = null,
            int retryCount = DefaultRetryCount,
            TimeSpan? initialDelay = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(shouldRetry);
            return Resilience.RetryAsync(
                operation: () => connection.ExecuteAsync(new CommandDefinition(
                    sql, param, commandTimeout: commandTimeout, commandType: commandType, cancellationToken: cancellationToken)),
                retryCount: TransactionRetryCount(retryCount, null),
                initialDelay: initialDelay ?? DefaultInitialDelay,
                shouldRetry: ex => Transformations.Sql.SqlTransientFaultDetector.IsTransient(ex) && shouldRetry(ex),
                cancellationToken: cancellationToken);
        }

        /// <summary>
        /// Executes a scalar query with automatic retry on transient SQL faults.
        /// </summary>
        /// <remarks>Use only for read-only commands. Stored procedures may write data and must
        /// be safe to repeat before using these helpers. Retry transactions as complete units.</remarks>
        /// <typeparam name="T">The scalar result type.</typeparam>
        /// <param name="connection">The database connection.</param>
        /// <param name="sql">The SQL query.</param>
        /// <param name="param">The query parameters.</param>
        /// <param name="transaction">The transaction to use.</param>
        /// <param name="commandTimeout">Command timeout in seconds.</param>
        /// <param name="commandType">The command type.</param>
        /// <param name="retryCount">Number of retries after the initial attempt.</param>
        /// <param name="initialDelay">Initial delay before first retry (doubles each retry).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The scalar result.</returns>
        public static Task<T?> ExecuteScalarWithRetryAsync<T>(
            this IDbConnection connection,
            string sql,
            object? param = null,
            IDbTransaction? transaction = null,
            int? commandTimeout = null,
            CommandType? commandType = null,
            int retryCount = DefaultRetryCount,
            TimeSpan? initialDelay = null,
            CancellationToken cancellationToken = default)
        {
            return Resilience.RetryAsync(
                operation: () =>
                {
                    var command = new CommandDefinition(sql, param, transaction, commandTimeout, commandType, cancellationToken: cancellationToken);
                    return connection.ExecuteScalarAsync<T?>(command);
                },
                retryCount: TransactionRetryCount(retryCount, transaction),
                initialDelay: initialDelay ?? DefaultInitialDelay,
                shouldRetry: Transformations.Sql.SqlTransientFaultDetector.IsTransient,
                cancellationToken: cancellationToken);
        }

        // Connections can enlist in a TransactionScope even when no IDbTransaction was passed to Dapper.
        private static int TransactionRetryCount(int retryCount, IDbTransaction? transaction) =>
            transaction is null && System.Transactions.Transaction.Current is null ? retryCount : 0;
    }
}
