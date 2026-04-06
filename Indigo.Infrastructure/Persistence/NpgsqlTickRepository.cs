using System.Text;
using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Domain.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Indigo.Infrastructure.Persistence;

public sealed class NpgsqlTickRepository : ITickRepository
{
    private readonly string _connectionString;
    private readonly Dictionary<string, int> _sourceIdMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<NpgsqlTickRepository> _logger;

    public NpgsqlTickRepository(
        IOptions<DatabaseOptions> options,
        ILogger<NpgsqlTickRepository> logger)
    {
        _connectionString = options.Value.ConnectionString;
        _logger = logger;
    }

    public async Task SeedSourcesAsync(IEnumerable<string> sourceNames, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        foreach (var sourceName in sourceNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            const string sql = """
                INSERT INTO sources (name)
                VALUES ($1)
                ON CONFLICT (name) DO UPDATE
                SET name = EXCLUDED.name
                RETURNING id;
                """;

            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue(sourceName);
            var result = await command.ExecuteScalarAsync(cancellationToken);
            var id = Convert.ToInt32(result, System.Globalization.CultureInfo.InvariantCulture);

            _sourceIdMap[sourceName] = id;
            _logger.LogDebug("Seeded source {Source} with id {SourceId}.", sourceName, id);
        }
    }

    public IReadOnlyDictionary<string, int> GetSourceIdMap() => _sourceIdMap;

    public async Task BulkInsertAsync(IReadOnlyCollection<NormalizedTick> ticks, CancellationToken cancellationToken)
    {
        if (ticks.Count == 0)
        {
            return;
        }

        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var sql = new StringBuilder(
            "INSERT INTO ticks (source, ticker, price, volume, exchange_ts, received_ts, raw_payload) VALUES ");

        await using var command = new NpgsqlCommand
        {
            Connection = connection
        };

        var parameterIndex = 1;
        var rows = new List<string>(ticks.Count);
        foreach (var tick in ticks)
        {
            rows.Add($"(${parameterIndex},${parameterIndex + 1},${parameterIndex + 2},${parameterIndex + 3},${parameterIndex + 4},${parameterIndex + 5},${parameterIndex + 6}::jsonb)");
            command.Parameters.AddWithValue(tick.Source);
            command.Parameters.AddWithValue(tick.Ticker);
            command.Parameters.AddWithValue(tick.Price);
            command.Parameters.AddWithValue(tick.Volume);
            command.Parameters.AddWithValue(tick.ExchangeTimestamp);
            command.Parameters.AddWithValue(tick.ReceivedAt);
            command.Parameters.AddWithValue(tick.RawPayload);
            parameterIndex += 7;
        }

        sql.Append(string.Join(',', rows));
        sql.Append(" ON CONFLICT DO NOTHING;");
        command.CommandText = sql.ToString();

        var affected = await command.ExecuteNonQueryAsync(cancellationToken);
        _logger.LogDebug("Bulk insert wrote {Affected} rows from batch of {Count}.", affected, ticks.Count);
    }
}
