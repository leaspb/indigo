using Indigo.Api.HostedServices;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Indigo.Tests.Api;

internal sealed class ServiceContext
{
    public RedisSubscriberService Service { get; init; } = null!;
    public ISubscriber Subscriber { get; init; } = null!;
    public IClientProxy AllProxy { get; init; } = null!;
    public ILogger<RedisSubscriberService> Logger { get; init; } = null!;
}
