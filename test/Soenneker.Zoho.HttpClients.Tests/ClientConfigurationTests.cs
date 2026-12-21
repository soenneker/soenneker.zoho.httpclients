using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Utils.HttpClientCache;

namespace Soenneker.Zoho.HttpClients.Tests;

public sealed class ClientConfigurationTests
{
    [Test]
    public async Task CachedClientAndNewProviderUseIndependentSettings(CancellationToken cancellationToken)
    {
        using var cache = new HttpClientCache();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Zoho:ApiKey"] = "sample";

        await using var first = new ZohoOpenApiHttpClient(cache, config);
        var original = await first.Get(cancellationToken);
        if (original.BaseAddress != new Uri("https://www.zohoapis.com/crm/v8/"))
            throw new InvalidOperationException("Unexpected initial endpoint.");
        if (original.DefaultRequestHeaders.GetValues("Authorization").Single() != "Zoho-oauthtoken sample")
            throw new InvalidOperationException("Unexpected default header.");

        config["Zoho:ClientBaseUrl"] = "https://override.invalid/api/";
        config["Zoho:AuthHeaderName"] = "X-Example";
        config["Zoho:AuthHeaderValueTemplate"] = "key-{token}-{token}";
        if (!ReferenceEquals(original, await first.Get(cancellationToken)))
            throw new InvalidOperationException("The cached client changed.");

        await using var second = new ZohoOpenApiHttpClient(cache, config);
        var client = await second.Get(cancellationToken);
        if (ReferenceEquals(original, client) || client.BaseAddress != new Uri("https://override.invalid/api/"))
            throw new InvalidOperationException("New provider did not use the configured endpoint.");
        if (client.DefaultRequestHeaders.GetValues("X-Example").Single() != "key-sample-sample")
            throw new InvalidOperationException("Custom token substitution failed.");
        var other = await second.Get("other", cancellationToken);
        if (ReferenceEquals(client, other) || other.DefaultRequestHeaders.GetValues("X-Example").Single() != "key-other-other")
            throw new InvalidOperationException("Credentials shared a client.");
    }
}
