using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Soenneker.Zoho.HttpClients.Abstract;
using Soenneker.Zoho.HttpClients.Registrars;

namespace Soenneker.Zoho.HttpClients.Tests;

public sealed class ClientLookupTests
{
    [Test]
    public async Task KeyChangesSelectTheCorrectClient(CancellationToken cancellationToken)
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Zoho:ApiKey"] = "first";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        services.AddZohoOpenApiHttpClientAsScoped();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var transport = scope.ServiceProvider.GetRequiredService<IZohoOpenApiHttpClient>();
        var first = await transport.Get(cancellationToken);
        if (!ReferenceEquals(first, await transport.Get(cancellationToken)))
            throw new InvalidOperationException("An unchanged key lost its cached client.");

        config["Zoho:ApiKey"] = "second";
        if (ReferenceEquals(first, await transport.Get(cancellationToken)))
            throw new InvalidOperationException("A changed key reused the previous client.");

        config["Zoho:ApiKey"] = "first";
        if (!ReferenceEquals(first, await transport.Get(cancellationToken)))
            throw new InvalidOperationException("Restoring a key did not select its original client.");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Concurrent_keys_are_released_on_scope_disposal(bool asyncDispose, CancellationToken cancellationToken)
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Zoho:ApiKey"] = "first";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        services.AddZohoOpenApiHttpClientAsScoped();
        await using var provider = services.BuildServiceProvider();
        var scope = provider.CreateAsyncScope();
        var clients = new System.Net.Http.HttpClient[32];
        try
        {
            var transport = scope.ServiceProvider.GetRequiredService<IZohoOpenApiHttpClient>();
            await Parallel.ForAsync(0, clients.Length, cancellationToken, async (index, token) =>
            {
                clients[index] = await transport.Get($"example-{index}", token);
            });
        }
        finally
        {
            if (asyncDispose)
                await scope.DisposeAsync();
            else
                scope.Dispose();
        }

        foreach (var client in clients)
        {
            try
            {
                client.CancelPendingRequests();
                throw new InvalidOperationException("The scope left a cached client active.");
            }
            catch (ObjectDisposedException)
            {
                // Expected after the owning scope has released the client.
            }
        }
    }
}
