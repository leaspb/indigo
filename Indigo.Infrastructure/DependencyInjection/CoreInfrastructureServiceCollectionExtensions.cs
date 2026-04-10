using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Infrastructure.Caching;
using Indigo.Infrastructure.Messaging;
using Indigo.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StackExchange.Redis;

namespace Indigo.Infrastructure.DependencyInjection;

public static class CoreInfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddCoreInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var databaseOptions = configuration
            .GetSection(DatabaseOptions.SectionName)
            .Get<DatabaseOptions>()
            ?? throw new InvalidOperationException("Database configuration is missing.");

        var redisOptions = configuration
            .GetSection(RedisOptions.SectionName)
            .Get<RedisOptions>()
            ?? throw new InvalidOperationException("Redis configuration is missing.");

        services.AddSingleton(_ => NpgsqlDataSource.Create(databaseOptions.ConnectionString));
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var connectionOptions = ConfigurationOptions.Parse(redisOptions.ConnectionString);
            connectionOptions.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(connectionOptions);
        });

        services.AddSingleton<ISchemaManager, NpgsqlSchemaManager>();
        services.AddSingleton<ITickRepository, NpgsqlTickRepository>();
        services.AddSingleton<ITickCache, RedisTickCache>();
        services.AddSingleton<ITickPublisher, RedisTickPublisher>();

        return services;
    }
}
