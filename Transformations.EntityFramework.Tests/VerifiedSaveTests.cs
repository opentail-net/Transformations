using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NUnit.Framework;
using Transformations.EntityFramework;

namespace Transformations.EntityFramework.Tests;

[TestFixture]
public class VerifiedSaveTests
{
    [TestCase(true, 2)]
    [TestCase(true, 0)]
    [TestCase(false, 2)]
    public void Save_VerifiesCommitBeforeRetrying(bool commitBeforeFailure, int retryCount)
    {
        string connectionString = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        using var anchor = new SqliteConnection(connectionString);
        anchor.Open();
        var failure = new CommitFailureInterceptor(commitBeforeFailure);
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite(connectionString).AddInterceptors(failure).Options;
        var readOptions = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connectionString).Options;
        using var context = new TestDbContext(options);
        context.Database.EnsureCreated();
        context.TestEntities.Add(new TestEntity { Id = 42, Name = "operation-42" });
        int verifications = 0;
        int count = context.SaveChangesWithRetryAsync(async ct =>
        {
            verifications++;
            using var reader = new TestDbContext(readOptions);
            return await reader.TestEntities.AsNoTracking().AnyAsync(e => e.Id == 42, ct);
        }, retryCount: retryCount, initialDelay: TimeSpan.Zero).GetAwaiter().GetResult();

        using var check = new TestDbContext(readOptions);
        Assert.That(count, Is.EqualTo(1));
        Assert.That(verifications, Is.EqualTo(1));
        Assert.That(failure.CommitAttempts, Is.EqualTo(commitBeforeFailure ? 1 : 2));
        Assert.That(check.TestEntities.Count(), Is.EqualTo(1));
        Assert.That(context.Entry(context.TestEntities.Local.Single()).State, Is.EqualTo(EntityState.Unchanged));
    }

    [Test]
    public void Save_ExistingTransactionRequiresCallerManagedRetries()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlite(connection).Options;
        using var context = new TestDbContext(options);
        context.Database.EnsureCreated();
        using var transaction = context.Database.BeginTransaction();
        Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesWithRetryAsync(_ => Task.FromResult(true)));
    }

    [Test]
    public void LegacySave_DoesNotRetryAnUnverifiedFailure()
    {
        var options = new DbContextOptionsBuilder<FailingContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        using var context = new FailingContext(options);
#pragma warning disable CS0618
        Assert.ThrowsAsync<TimeoutException>(() => context.SaveChangesWithRetryAsync(initialDelay: TimeSpan.Zero));
#pragma warning restore CS0618
        Assert.That(context.Attempts, Is.EqualTo(1));
    }

    private sealed class FailingContext(DbContextOptions<FailingContext> options) : DbContext(options)
    {
        public int Attempts { get; private set; }
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            Attempts++;
            throw new TimeoutException("Acknowledgement lost");
        }
    }

    private sealed class CommitFailureInterceptor(bool commitBeforeFailure) : DbTransactionInterceptor
    {
        public int CommitAttempts { get; private set; }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            CommitAttempts++;
            if (!commitBeforeFailure && CommitAttempts == 1) throw new TimeoutException("Commit failed");
            return ValueTask.FromResult(result);
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (commitBeforeFailure && CommitAttempts == 1) throw new TimeoutException("Acknowledgement lost");
            return Task.CompletedTask;
        }
    }
}
