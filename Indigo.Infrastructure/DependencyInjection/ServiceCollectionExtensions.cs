using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Application.Services;
using Indigo.Domain.Constants;
using Indigo.Infrastructure.Caching;
using Indigo.Infrastructure.Exchanges;
using Indigo.Infrastructure.Messaging;
using Indigo.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StackExchange.Redis;

namespace Indigo.Infrastructure.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddIndigoSharedOptions(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.ConnectionString), "Database:ConnectionString must not be empty.")
            .Validate(options => options.RetentionDays > 0, "Database:RetentionDays must be greater than 0.")
            .ValidateOnStart();

        services
            .AddOptions<RedisOptions>()
            .Bind(configuration.GetSection(RedisOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.ConnectionString), "Redis:ConnectionString must not be empty.")
            .ValidateOnStart();

        services
            .AddOptions<PriceFormatOptions>()
            .Bind(configuration.GetSection(PriceFormatOptions.SectionName))
            .Validate(
                options => options.DecimalsByTicker.All(pair => !string.IsNullOrWhiteSpace(pair.Key) && pair.Value >= 0),
                "PriceFormats:DecimalsByTicker must contain non-empty tickers with non-negative decimal values.")
            .ValidateOnStart();

        return services;
    }

    public static IServiceCollection AddIndigoApiOptions(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<ApiOptions>()
            .Bind(configuration.GetSection(ApiOptions.SectionName))
            .Validate(
                options => options.CorsOrigins.All(origin => !string.IsNullOrWhiteSpace(origin)),
                "Api:CorsOrigins must not contain empty values.")
            .ValidateOnStart();

        return services;
    }

    public static IServiceCollection AddIndigoWorkerOptions(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<PipelineOptions>()
            .Bind(configuration.GetSection(PipelineOptions.SectionName))
            .Validate(options => options.DedupWindowSize > 0, "Pipeline:DedupWindowSize must be greater than 0.")
            .Validate(options => options.BatchSize > 0, "Pipeline:BatchSize must be greater than 0.")
            .Validate(options => options.FlushIntervalMs > 0, "Pipeline:FlushIntervalMs must be greater than 0.")
            .Validate(options => options.ChannelCapacity > 0, "Pipeline:ChannelCapacity must be greater than 0.")
            .Validate(options => options.ChannelWarnThresholdPercent is >= 1 and <= 100, "Pipeline:ChannelWarnThresholdPercent must be between 1 and 100.")
            .Validate(options => options.BatchWriterRetryCount >= 0, "Pipeline:BatchWriterRetryCount must be greater than or equal to 0.")
            .Validate(options => options.ReconnectMaxDelaySeconds > 0, "Pipeline:ReconnectMaxDelaySeconds must be greater than 0.")
            .ValidateOnStart();

        services.AddIndigoExchangeOptions(configuration);

        return services;
    }

    public static IServiceCollection AddIndigoExchangeOptions(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<List<ExchangeOptions>>()
            .Bind(configuration.GetSection(ExchangeOptions.SectionName))
            .Validate(options => options.Count > 0, "Exchanges must contain at least one configured exchange.")
            .ValidateOnStart();

        return services;
    }

    public static IServiceCollection AddIndigoCoreInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        AddCoreServices(services, configuration);

        return services;
    }

    public static IServiceCollection AddIndigoExchangeIngestion(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        AddExchangeServices(services, configuration);

        return services;
    }

    private static void AddCoreServices(IServiceCollection services, IConfiguration configuration)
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
    }

    private static void AddExchangeServices(IServiceCollection services, IConfiguration configuration)
    {
        var exchangeOptions = configuration
            .GetSection(ExchangeOptions.SectionName)
            .Get<List<ExchangeOptions>>() ?? [];

        ValidateExchangeOptions(exchangeOptions);

        foreach (var options in exchangeOptions)
        {
            var symbols = ResolveSymbols(options);
            AddConfiguredExchangeClient(services, options.Name, symbols);

            services.AddSingleton<IExchangeSymbolMapper>(_ => new ConfigExchangeSymbolMapper(options.Name, options.SymbolMappings));
        }
    }

    private static readonly IReadOnlyDictionary<string, Action<IServiceCollection, IReadOnlyCollection<string>>> ExchangeRegistrations =
        new Dictionary<string, Action<IServiceCollection, IReadOnlyCollection<string>>>(StringComparer.OrdinalIgnoreCase)
        {
            [ExchangeNames.Binance] = Register<BinanceExchangeClient>(),
            [ExchangeNames.Bybit]   = Register<BybitExchangeClient>(),
            [ExchangeNames.Kraken]  = Register<KrakenExchangeClient>(),
        };

    private static Action<IServiceCollection, IReadOnlyCollection<string>> Register<T>()
        where T : BaseExchangeClient
        => (services, symbols) =>
            services.AddSingleton<IExchangeClient>(sp =>
            {
                var pipelineOptions = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PipelineOptions>>().Value;
                var maxReconnectDelay = TimeSpan.FromSeconds(pipelineOptions.ReconnectMaxDelaySeconds);
                return ActivatorUtilities.CreateInstance<T>(sp, symbols, maxReconnectDelay);
            });

    private static void AddConfiguredExchangeClient(
        IServiceCollection services,
        string exchangeName,
        IReadOnlyCollection<string> symbols)
    {
        if (!ExchangeRegistrations.TryGetValue(exchangeName, out var register))
        {
            throw new InvalidOperationException($"Unsupported exchange '{exchangeName}' in configuration.");
        }

        register(services, symbols);
    }

    private static string[] ResolveSymbols(ExchangeOptions options)
        => options.SymbolMappings.Keys
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static void ValidateExchangeOptions(IReadOnlyCollection<ExchangeOptions> exchangeOptions)
    {
        if (exchangeOptions.Count == 0)
        {
            throw new InvalidOperationException("At least one exchange must be configured.");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var options in exchangeOptions)
        {
            if (string.IsNullOrWhiteSpace(options.Name))
            {
                throw new InvalidOperationException("Each configured exchange must have a non-empty name.");
            }

            if (!names.Add(options.Name))
            {
                throw new InvalidOperationException($"Duplicate exchange '{options.Name}' found in configuration.");
            }

            if (options.SymbolMappings.Count == 0)
            {
                throw new InvalidOperationException($"Exchange '{options.Name}' must define at least one symbol mapping.");
            }

            foreach (var pair in options.SymbolMappings)
            {
                if (string.IsNullOrWhiteSpace(pair.Key))
                {
                    throw new InvalidOperationException($"Exchange '{options.Name}' contains an empty source symbol in SymbolMappings.");
                }

                if (string.IsNullOrWhiteSpace(pair.Value))
                {
                    throw new InvalidOperationException($"Exchange '{options.Name}' contains an empty canonical ticker for symbol '{pair.Key}'.");
                }
            }
        }
    }
}
