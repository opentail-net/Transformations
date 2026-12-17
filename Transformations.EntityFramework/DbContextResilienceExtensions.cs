using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Transformations.Sql;

namespace Transformations.EntityFramework
{
    /// <summary>Resilient save extensions for a DbContext.</summary>
    public static class DbContextResilienceExtensions
    {
        /// <summary>Default number of verified retries.</summary>
        public const int DefaultRetryCount = 3;

        /// <summary>Default initial delay before a verified retry.</summary>
        public static readonly TimeSpan DefaultInitialDelay = TimeSpan.FromMilliseconds(200);

        /// <summary>
        /// Saves once. To retry safely, use the overload accepting a verification callback.
        /// </summary>
        /// <remarks>
        /// Without a way to verify an ambiguous commit, writes cannot safely be retried.
        /// The retry settings are retained for source compatibility and do not trigger retries.
        /// </remarks>
        [Obsolete("Use the overload with a verifySucceeded callback to enable safe retries.")]
        public static Task<int> SaveChangesWithRetryAsync(
            this DbContext context,
            int retryCount = DefaultRetryCount,
            TimeSpan? initialDelay = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(context);
            ValidateRetrySettings(retryCount, initialDelay ?? DefaultInitialDelay);
            return SaveOnceAsync(context, cancellationToken);
        }

        /// <summary>Saves once. Use the verification overload to enable retries.</summary>
        /// <remarks>Exception filters are retained for source compatibility and do not trigger retries.</remarks>
        [Obsolete("Use the overload with a verifySucceeded callback to enable safe retries.")]
        public static Task<int> SaveChangesWithRetryAsync(
            this DbContext context,
            int retryCount,
            TimeSpan? initialDelay,
            IEnumerable<Type>? retryOnExceptions,
            IEnumerable<Type>? failFastExceptions,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(context);
            ValidateRetrySettings(retryCount, initialDelay ?? DefaultInitialDelay);
            return SaveOnceAsync(context, cancellationToken);
        }

        /// <summary>
        /// Saves in a transaction, verifying an ambiguous commit before retrying transient SQL faults.
        /// </summary>
        /// <remarks>
        /// The callback must query durable database state using a stable operation identifier.
        /// Return true only when the entire operation committed. Use a separate context or an
        /// untracked database query. The caller must manage retries for an existing transaction.
        /// </remarks>
        /// <param name="context">The context to save.</param>
        /// <param name="verifySucceeded">Checks whether the transaction committed.</param>
        /// <param name="retryCount">Maximum retries after the first attempt.</param>
        /// <param name="initialDelay">Initial delay, doubled on each retry up to 30 seconds.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The number of state entries written.</returns>
        public static async Task<int> SaveChangesWithRetryAsync(
            this DbContext context,
            Func<CancellationToken, Task<bool>> verifySucceeded,
            int retryCount = DefaultRetryCount,
            TimeSpan? initialDelay = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(verifySucceeded);
            TimeSpan delay = initialDelay ?? DefaultInitialDelay;
            ValidateRetrySettings(retryCount, delay);
            if (context.Database.CurrentTransaction != null || System.Transactions.Transaction.Current != null)
                throw new InvalidOperationException("The caller must manage retries for an existing transaction.");

            var strategy = new VerifiedSaveStrategy(context, retryCount, delay);
            int count = await strategy.ExecuteInTransactionAsync<int>(
                ct => context.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct),
                verifySucceeded,
                cancellationToken).ConfigureAwait(false);
            context.ChangeTracker.AcceptAllChanges();
            return count;
        }

        // An execution strategy with no retries also prevents a configured provider strategy
        // from independently replaying this unverified write.
        private static Task<int> SaveOnceAsync(DbContext context, CancellationToken cancellationToken) =>
            new VerifiedSaveStrategy(context, 0, TimeSpan.Zero)
                .ExecuteAsync(ct => context.SaveChangesAsync(ct), cancellationToken);

        private static void ValidateRetrySettings(int retryCount, TimeSpan delay)
        {
            if (retryCount < 0) throw new ArgumentOutOfRangeException(nameof(retryCount));
            if (delay < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(delay));
        }

        private sealed class VerifiedSaveStrategy : ExecutionStrategy
        {
            private readonly TimeSpan initialDelay;
            private readonly bool allowRetries;

            public VerifiedSaveStrategy(DbContext context, int retryCount, TimeSpan initialDelay)
                : base(context, retryCount, TimeSpan.FromSeconds(30))
            {
                this.initialDelay = initialDelay;
                allowRetries = retryCount > 0;
            }

            protected override bool ShouldRetryOn(Exception exception) =>
                allowRetries && IsTransient(exception);

            protected override bool ShouldVerifySuccessOn(Exception exception) => IsTransient(exception);

            private static bool IsTransient(Exception exception) =>
                exception is not OperationCanceledException and not DbUpdateConcurrencyException
                && SqlTransientFaultDetector.IsTransient(exception);

            protected override TimeSpan? GetNextDelay(Exception lastException)
            {
                if (base.GetNextDelay(lastException) == null) return null;
                double ticks = Math.Min(TimeSpan.FromSeconds(30).Ticks,
                    initialDelay.Ticks * Math.Pow(2, ExceptionsEncountered.Count - 1));
                return TimeSpan.FromTicks((long)ticks);
            }
        }
    }
}
