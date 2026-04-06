using Indigo.Application.Abstractions;
using Indigo.Application.Options;
using Indigo.Infrastructure.Caching;
using Indigo.Infrastructure.DependencyInjection;
using Indigo.Infrastructure.Messaging;
using Indigo.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Indigo.Tests.Infrastructure;

public sealed class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddIndigoCoreInfrastructure_RegistersProductionInfrastructure()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{DatabaseOptions.SectionName}:ConnectionString"] = "Host=localhost;Database=indigo;Username=postgres;Password=postgres",
                [$"{DatabaseOptions.SectionName}:RetentionDays"] = "7",
                [$"{RedisOptions.SectionName}:ConnectionString"] = "localhost:6379",
            })
            .Build();

        services.AddLogging();
        services.AddIndigoSharedOptions(configuration);
        services.AddIndigoCoreInfrastructure(configuration);

        var provider = services.BuildServiceProvider();

        Assert.IsType<NpgsqlSchemaManager>(provider.GetRequiredService<ISchemaManager>());
        Assert.IsType<NpgsqlTickRepository>(provider.GetRequiredService<ITickRepository>());
        Assert.IsType<RedisTickCache>(provider.GetRequiredService<ITickCache>());
        Assert.IsType<RedisTickPublisher>(provider.GetRequiredService<ITickPublisher>());
        Assert.NotNull(provider.GetRequiredService<IConnectionMultiplexer>());
    }
}
