using System.Globalization;
using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Indigo.Infrastructure.Persistence;

public sealed class NpgsqlSchemaManager : ISchemaManager
{
    /// <summary>
    /// PostgreSQL advisory lock key used to serialize concurrent schema migrations.
    /// Chosen as an arbitrary large integer to avoid collisions with other application locks.
    /// </summary>
    private const long SchemaLockKey = 670_031_001;
    private readonly string _connectionString;
    private readonly int _retentionDays;
    private readonly ILogger<NpgsqlSchemaManager> _logger;

    public NpgsqlSchemaManager(
        IOptions<DatabaseOptions> options,
        ILogger<NpgsqlSchemaManager> logger)
    {
        _connectionString = options.Value.ConnectionString;
        _retentionDays = options.Value.RetentionDays;
        _logger = logger;
    }

    public async Task ApplyMigrationAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            CREATE TABLE IF NOT EXISTS sources (
                id   SERIAL PRIMARY KEY,
                name VARCHAR(50) UNIQUE NOT NULL
            );

            CREATE TABLE IF NOT EXISTS ticks (
                id          BIGSERIAL      NOT NULL,
                source      VARCHAR(50)    NOT NULL,
                ticker      VARCHAR(30)    NOT NULL,
                price       NUMERIC(36,18) NOT NULL,
                volume      NUMERIC(36,18) NOT NULL,
                exchange_ts TIMESTAMPTZ    NOT NULL,
                received_ts TIMESTAMPTZ    NOT NULL,
                raw_payload JSONB          NOT NULL
            ) PARTITION BY RANGE (exchange_ts);
            """;

        await ExecuteSchemaChangeAsync(
            async (connection, transaction) =>
            {
                await using var command = new NpgsqlCommand(sql, connection, transaction);
                await command.ExecuteNonQueryAsync(cancellationToken);
            },
            cancellationToken);

        _logger.LogInformation("Schema applied.");
    }

    public async Task EnsurePartitionsExistAsync(CancellationToken cancellationToken)
    {
        var today = DateTime.UtcNow.Date;
        var tomorrow = today.AddDays(1);

        await ExecuteSchemaChangeAsync(
            async (connection, transaction) =>
            {
                await EnsurePartitionExistsAsync(connection, transaction, today, cancellationToken);
                await EnsurePartitionExistsAsync(connection, transaction, tomorrow, cancellationToken);
            },
            cancellationToken);
    }

    public async Task DropOldPartitionsAsync(CancellationToken cancellationToken)
    {
        var cutoff = DateTime.UtcNow.Date.AddDays(-_retentionDays);

        await ExecuteSchemaChangeAsync(
            async (connection, transaction) =>
            {
                const string listSql = """
                    SELECT tablename
                    FROM pg_tables
                    WHERE schemaname = 'public'
                      AND tablename LIKE 'ticks_%'
                      AND tablename ~ '^ticks_\d{8}$';
                    """;

                await using var listCommand = new NpgsqlCommand(listSql, connection, transaction);
                await using var reader = await listCommand.ExecuteReaderAsync(cancellationToken);

                var partitionsToDrop = new List<string>();
                while (await reader.ReadAsync(cancellationToken))
                {
                    var tableName = reader.GetString(0);
                    var suffix = tableName["ticks_".Length..];
                    if (!DateTime.TryParseExact(suffix, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var partitionDate))
                    {
                        continue;
                    }

                    if (partitionDate < cutoff)
                    {
                        partitionsToDrop.Add(tableName);
                    }
                }

                await reader.CloseAsync();

                foreach (var tableName in partitionsToDrop)
                {
                    await using var dropCommand = new NpgsqlCommand($"""DROP TABLE IF EXISTS "{tableName}";""", connection, transaction);
                    await dropCommand.ExecuteNonQueryAsync(cancellationToken);
                    _logger.LogInformation("Dropped old partition {Partition}.", tableName);
                }
            },
            cancellationToken);
    }

    private static async Task EnsurePartitionExistsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        DateTime date,
        CancellationToken cancellationToken)
    {
        var tableName = $"ticks_{date:yyyyMMdd}";
        var fromValue = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var toValue = date.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var sql =
            $"""CREATE TABLE IF NOT EXISTS "{tableName}" PARTITION OF ticks FOR VALUES FROM ('{fromValue}') TO ('{toValue}');""";

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task ExecuteSchemaChangeAsync(
        Func<NpgsqlConnection, NpgsqlTransaction, Task> action,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var lockCommand = new NpgsqlCommand("SELECT pg_advisory_xact_lock($1);", connection, transaction))
        {
            lockCommand.Parameters.AddWithValue(SchemaLockKey);
            await lockCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await action(connection, transaction);
        await transaction.CommitAsync(cancellationToken);

        _logger.LogDebug("Schema change completed under advisory lock.");
    }
}
