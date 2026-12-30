using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace GhaylStack.DbMigrator;

internal static class PostgresMigratorLock
{
    // All migrator versions must contend for the same signed bigint.
    private const long LockKey = unchecked((long)0xFE514EC0DEB1ADE4UL);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(2);

    public static async Task WaitForDatabaseAsync(
        string connectionString, ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(logger);
        cancellationToken.ThrowIfCancellationRequested();

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(WaitLimit);
        TimeSpan pause = TimeSpan.FromSeconds(1);
        try
        {
            while (true)
            {
                deadline.Token.ThrowIfCancellationRequested();
                try
                {
                    await using var probe = Session(connectionString);
                    await probe.OpenAsync(deadline.Token).ConfigureAwait(false);
                    return;
                }
                catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InvalidCatalogName)
                {
                    // The server is accepting connections. Provisioning is a separate write decision.
                    return;
                }
                catch (Exception error) when (CanRetry(error))
                {
                    MigratorText.Report(logger, "Waiting for PostgreSQL.", "في انتظار اتصال PostgreSQL.");
                    await Task.Delay(pause, deadline.Token).ConfigureAwait(false);
                    pause = TimeSpan.FromSeconds(Math.Min(10, pause.TotalSeconds * 1.5));
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException(MigratorText.Select(
                "PostgreSQL was unavailable for two minutes.",
                "تعذّر الاتصال بقاعدة PostgreSQL لمدة دقيقتين."));
        }
    }

    public static async Task<IAsyncDisposable> AcquireAsync(
        string connectionString, ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(logger);
        cancellationToken.ThrowIfCancellationRequested();

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(WaitLimit);
        await using var candidate = new PendingSession(connectionString);
        try
        {
            await candidate.TakeAsync(deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            return candidate.Transfer(logger);
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            MigratorText.Report(logger, "Database absent. No target lock held.", "قاعدة البيانات غير موجودة. لم يُحجز قفل عليها.");
            return new AbsentDatabase();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException(MigratorText.Select(
                "Timed out acquiring the catalog lock.", "انتهت مهلة انتظار قفل السجل."));
        }
    }

    internal static bool IsMissing(IAsyncDisposable lease) => lease is AbsentDatabase;

    private static NpgsqlConnection Session(string connectionString)
    {
        // An advisory lock belongs to one physical session. Never pool or multiplex it.
        var options = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = false,
            Enlist = false
        };
        return new NpgsqlConnection(options.ConnectionString);
    }

    private static bool CanRetry(Exception exception) => exception switch
    {
        PostgresException server => server.IsTransient,
        NpgsqlException or SocketException or TimeoutException => true,
        _ => false
    };

    private sealed class AbsentDatabase : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // Closing an unclaimed session also releases a lock granted just as cancellation arrived.
    private sealed class PendingSession(string connectionString) : IAsyncDisposable
    {
        private NpgsqlConnection? _connection = Session(connectionString);

        internal async Task TakeAsync(CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(_connection is null, this);
            await _connection.OpenAsync(token).ConfigureAwait(false);
            await using var take = new NpgsqlCommand("SELECT pg_advisory_lock(@key)", _connection);
            take.CommandTimeout = (int)WaitLimit.TotalSeconds;
            take.Parameters.AddWithValue("key", LockKey);
            await take.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }

        internal Lease Transfer(ILogger logger)
        {
            ObjectDisposedException.ThrowIf(_connection is null, this);
            var owner = new Lease(_connection, logger);
            _connection = null;
            return owner;
        }

        public async ValueTask DisposeAsync()
        {
            if (_connection is not null)
            {
                await _connection.DisposeAsync().ConfigureAwait(false);
                _connection = null;
            }
        }
    }

    private sealed class Lease(NpgsqlConnection connection, ILogger logger) : IAsyncDisposable
    {
        private int _released;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0)
            {
                return;
            }

            try
            {
                await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", connection);
                release.CommandTimeout = 5;
                release.Parameters.AddWithValue("key", LockKey);
                if (await release.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false) is not true)
                {
                    MigratorText.Report(logger, "The session no longer held the catalog lock.", "لم يعد قفل السجل محجوزاً لهذه الجلسة.");
                }
            }
            catch (Exception error) when (error is NpgsqlException or InvalidOperationException or TimeoutException or SocketException)
            {
                MigratorText.Report(logger, "Closing the session to release the catalog lock.", "جارٍ إغلاق الجلسة لتحرير قفل السجل.");
            }
            finally
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
