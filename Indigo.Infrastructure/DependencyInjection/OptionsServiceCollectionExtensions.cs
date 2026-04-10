using Indigo.Application.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Indigo.Infrastructure.DependencyInjection;

public static class OptionsServiceCollectionExtensions
{
    public static IServiceCollection AddSharedOptions(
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

        return services;
    }

    public static IServiceCollection AddApiOptions(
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

    public static IServiceCollection AddWorkerOptions(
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
            .Validate(options => options.BatchWriterRetryDelayMs > 0, "Pipeline:BatchWriterRetryDelayMs must be greater than 0.")
            .Validate(options => options.ReconnectMaxDelaySeconds > 0, "Pipeline:ReconnectMaxDelaySeconds must be greater than 0.")
            .ValidateOnStart();

        services.AddExchangeOptions(configuration);

        return services;
    }

    public static IServiceCollection AddExchangeOptions(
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
}
