using System.Data;
using System.Data.Common;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NSubstitute;
using Shouldly;
using Xunit;

namespace GhaylStack.Framework.Tests.Persistence;

public sealed class PersistenceConnectionScopeTests
{
    private const string PostgresTarget = "Host=localhost;Database=ScopeA";
    private const string SqlTarget = "Server=localhost;Initial Catalog=ScopeA";

    [Fact]
    public void SyntaxValidationUsesExplicitOrConfiguredVendorAndLogsNoInput()
    {
        var settings = Options.Create(new DatabaseOptions { Provider = "pOsTgrEsQl" });
        var logger = Substitute.For<ILogger<ConnectionStringValidator>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var validator = new ConnectionStringValidator(settings, logger);

        validator.TryValidate(PostgresTarget).ShouldBeTrue();
        validator.TryValidate(SqlTarget, "mSsQl").ShouldBeTrue();
        validator.TryValidate("", "mssql").ShouldBeTrue();
        validator.TryValidate("", "postgresql").ShouldBeTrue();
        validator.TryValidate("malformed", "other").ShouldBeTrue();
        validator.TryValidate("Host=ScopeA;Port=bogus", " ").ShouldBeFalse();
        validator.TryValidate("ScopeA", "mssql").ShouldBeFalse();

        var fields = logger.ReceivedCalls().SelectMany(call => call.GetArguments()).ToArray();
        fields.OfType<Exception>().ShouldBeEmpty();
        fields.ShouldNotContain(field => field != null && field.ToString()!.Contains("ScopeA", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnlyVendorNamesFoldCaseAndScopeOwnsBothConnectionTypes()
    {
        using var pool = new ScopedDbConnectionProvider();
        using var other = new ScopedDbConnectionProvider();
        var postgres = pool.GetConnection("PostgreSQL", PostgresTarget).ShouldBeOfType<NpgsqlConnection>();
        postgres.State.ShouldBe(ConnectionState.Closed);
        pool.GetConnection("POSTGRESQL", PostgresTarget).ShouldBeSameAs(postgres);
        pool.GetConnection("POSTGRESQL", "Host=localhost;Database=scopea").ShouldNotBeSameAs(postgres);
        other.GetConnection("POSTGRESQL", PostgresTarget).ShouldNotBeSameAs(postgres);
        pool.GetConnection("mssql", SqlTarget).ShouldBeOfType<SqlConnection>().State.ShouldBe(ConnectionState.Closed);
        Should.Throw<InvalidOperationException>(() => pool.GetConnection("other", PostgresTarget));
        Should.Throw<ArgumentException>(() => pool.GetConnection(" ", PostgresTarget));
        Should.Throw<ArgumentException>(() => pool.GetConnection("mssql", " "));

        await pool.DisposeAsync();
        await pool.DisposeAsync();
        Should.Throw<ObjectDisposedException>(() => pool.GetConnection("mssql", SqlTarget));
    }

    [Theory]
    [InlineData("MSSQL", SqlTarget, true)]
    [InlineData("PostgreSQL", PostgresTarget, false)]
    public void ExistingConnectionsRemainCallerOwnedAndProductionRejectsSensitiveLogging(
        string provider, string target, bool retries)
    {
        using var scope = new ScopedDbConnectionProvider();
        var connection = scope.GetConnection(provider, target);
        var options = new DbContextOptionsBuilder().EnableSensitiveDataLogging()
            .ConfigureGhaylDatabase(provider, connection, "Synthetic.Migrations", isDevelopment: false)
            .Options;
        options.FindExtension<CoreOptionsExtension>()!.IsSensitiveDataLoggingEnabled.ShouldBeFalse();
        var relational = RelationalOptionsExtension.Extract(options);
        relational.IsConnectionOwned.ShouldBeFalse();
        relational.MigrationsAssembly.ShouldBe("Synthetic.Migrations");

        using var context = new DbContext(options);
        context.Database.GetDbConnection().ShouldBeSameAs(connection);
        context.Database.CreateExecutionStrategy().RetriesOnFailure.ShouldBe(retries);
    }

    [Fact]
    public async Task OutboxAndBusinessContextJoinOneTransactionAcrossSyncAndAsyncCalls()
    {
        var token = TestContext.Current.CancellationToken;
        var registry = new AmbientDbTransactionRegistry();
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(token);
        var options = new DbContextOptionsBuilder().UseSqlite(connection).AddInterceptors(registry).Options;
        using var business = new DbContext(options);
        using var outbox = new DbContext(options);
        await business.Database.ExecuteSqlRawAsync("CREATE TABLE StateChange (Id INTEGER PRIMARY KEY)", token);
        registry.Find(connection).ShouldBeNull();

        using (var unit = await business.Database.BeginTransactionAsync(token))
        {
            var active = registry.Find(connection).ShouldNotBeNull();
            active.ShouldBeSameAs(unit.GetDbTransaction());
            using var participant = await outbox.Database.UseTransactionAsync(active, token);
            await business.Database.ExecuteSqlRawAsync("INSERT INTO StateChange VALUES (1)", token);
            await outbox.Database.ExecuteSqlRawAsync("INSERT INTO StateChange VALUES (2)", token);
            await unit.RollbackAsync(token);
            registry.Find(connection).ShouldBeNull();
        }

        CommitBoth(business, outbox, registry, connection);
        var values = await business.Database.SqlQueryRaw<int>("SELECT Id AS Value FROM StateChange ORDER BY Id")
            .ToListAsync(token);
        values.ShouldBe([1, 2]);
    }

    private static void CommitBoth(DbContext business, DbContext outbox,
        AmbientDbTransactionRegistry registry, DbConnection connection)
    {
        using (var unit = business.Database.BeginTransaction())
        {
            var active = registry.Find(connection).ShouldNotBeNull();
            using var participant = outbox.Database.UseTransaction(active);
            business.Database.ExecuteSqlRaw("INSERT INTO StateChange VALUES (1)");
            outbox.Database.ExecuteSqlRaw("INSERT INTO StateChange VALUES (2)");
            unit.Commit();
            registry.Find(connection).ShouldBeNull();
        }
    }

    [Fact]
    public async Task CompletionUsesTransactionIdentityAfterDetachAndIgnoresStaleCallbacks()
    {
        var token = TestContext.Current.CancellationToken;
        var registry = new AmbientDbTransactionRegistry();
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var other = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(token);
        using DbTransaction first = await connection.BeginTransactionAsync(token);
        (await registry.TransactionUsedAsync(connection, null!, first, token)).ShouldBeSameAs(first);
        registry.Find(other).ShouldBeNull();
        registry.Find(null!).ShouldBeNull();
        await first.RollbackAsync(token);
        first.Connection.ShouldBeNull();
        await registry.TransactionRolledBackAsync(first, null!, token);
        registry.Find(connection).ShouldBeNull();

        using DbTransaction second = await connection.BeginTransactionAsync(token);
        (await registry.TransactionStartedAsync(connection, null!, second, token)).ShouldBeSameAs(second);
        await registry.TransactionFailedAsync(first, null!, token);
        registry.Find(connection).ShouldBeSameAs(second);
        await second.CommitAsync(token);
        await registry.TransactionCommittedAsync(second, null!, token);
        registry.Find(connection).ShouldBeNull();

        using DbTransaction third = await connection.BeginTransactionAsync(token);
        (await registry.TransactionStartedAsync(connection, null!, third, token)).ShouldBeSameAs(third);
        await third.RollbackAsync(token);
        await registry.TransactionFailedAsync(third, null!, token);
        registry.Find(connection).ShouldBeNull();
    }
}
