using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Application.Services;
using Indigo.Domain.Constants;
using Indigo.Infrastructure.Exchanges;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Indigo.Infrastructure.DependencyInjection;

public static class ExchangeIngestionServiceCollectionExtensions
{
    private static readonly IReadOnlyDictionary<string, Action<IServiceCollection, IReadOnlyCollection<string>>> ExchangeRegistrations =
        new Dictionary<string, Action<IServiceCollection, IReadOnlyCollection<string>>>(StringComparer.OrdinalIgnoreCase)
        {
            [ExchangeNames.Binance] = Register<BinanceExchangeClient>(),
            [ExchangeNames.Bybit] = Register<BybitExchangeClient>(),
            [ExchangeNames.Kraken] = Register<KrakenExchangeClient>(),
        };

    public static IServiceCollection AddExchangeIngestion(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var exchangeOptions = configuration
            .GetSection(ExchangeOptions.SectionName)
            .Get<List<ExchangeOptions>>() ?? [];

        ValidateExchangeOptions(exchangeOptions);

        foreach (var options in exchangeOptions)
        {
            var symbols = options.SymbolMappings.Keys
                .Where(symbol => !string.IsNullOrWhiteSpace(symbol))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            AddConfiguredExchangeClient(services, options.Name, symbols);
            services.AddSingleton<IExchangeSymbolMapper>(_ => new ConfigExchangeSymbolMapper(options.Name, options.SymbolMappings));
        }

        return services;
    }

    private static Action<IServiceCollection, IReadOnlyCollection<string>> Register<TExchangeClient>()
        where TExchangeClient : BaseExchangeClient
        => (services, symbols) =>
            services.AddSingleton<IExchangeClient>(serviceProvider =>
            {
                var pipelineOptions = serviceProvider
                    .GetRequiredService<Microsoft.Extensions.Options.IOptions<PipelineOptions>>()
                    .Value;

                return ActivatorUtilities.CreateInstance<TExchangeClient>(
                    serviceProvider,
                    symbols,
                    TimeSpan.FromSeconds(pipelineOptions.ReconnectMaxDelaySeconds));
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
