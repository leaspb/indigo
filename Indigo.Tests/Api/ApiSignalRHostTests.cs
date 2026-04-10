using System.Net;

namespace Indigo.Tests.Api;

/// <summary>
/// Host-level tests that verify the SignalR hub is mapped and reachable.
/// Boots the API via <see cref="ApiTestHostFactory"/> without live Redis or PostgreSQL.
/// </summary>
public sealed class ApiSignalRHostTests : IClassFixture<ApiTestHostFactory>, IDisposable
{
    private readonly HttpClient _client;

    public ApiSignalRHostTests(ApiTestHostFactory factory)
    {
        _client = factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
    }

    [Fact]
    public async Task Hub_NegotiateEndpoint_IsReachable()
    {
        var response = await _client.PostAsync("/hub/negotiate?negotiateVersion=1", null);

        Assert.NotEqual(HttpStatusCode.NotFound, response.StatusCode);
    }
}
