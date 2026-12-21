using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Dtos.HttpClientOptions;
using Soenneker.Extensions.Configuration;
using Soenneker.Hashing.XxHash;
using Soenneker.Zoho.HttpClients.Abstract;
using Soenneker.Utils.HttpClientCache.Abstract;

namespace Soenneker.Zoho.HttpClients;

/// <inheritdoc cref="IZohoOpenApiHttpClient" />
public sealed class ZohoOpenApiHttpClient : IZohoOpenApiHttpClient
{
    private readonly IHttpClientCache _httpClientCache;
    private readonly IConfiguration _configuration;
    private readonly string _baseUrl;
    private volatile Uri? _configuredUri;
    private readonly string _authHeaderName;
    private const string _defaultTemplate = "Zoho-oauthtoken {token}";
    private readonly string? _authHeaderValueTemplate;
    private readonly string _clientIdPrefix = CreateCacheKey();

    private readonly ConditionalWeakTable<string, ClientLookup> _lookups = new();
    private readonly Lock _clientIdsLock = new();
    private string? _firstClientId;
    private HashSet<string>? _otherClientIds;

    private const string _prodBaseUrl = "https://www.zohoapis.com/crm/v8/";

    public ZohoOpenApiHttpClient(IHttpClientCache httpClientCache, IConfiguration config)
    {
        _httpClientCache = httpClientCache;
        _configuration = config;
        _baseUrl = config["Zoho:ClientBaseUrl"] ?? _prodBaseUrl;
        _authHeaderName = config["Zoho:AuthHeaderName"] ?? "Authorization";
        _authHeaderValueTemplate = config["Zoho:AuthHeaderValueTemplate"];
    }

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default)
    {
        string accessToken = _configuration["Zoho:AccessToken"] ?? _configuration.GetStringStrict("Zoho:ApiKey");
        return Get(accessToken, _baseUrl, cancellationToken);
    }

    public ValueTask<HttpClient> Get(string apiKey, CancellationToken cancellationToken = default)
    {
        return Get(apiKey, _baseUrl, cancellationToken);
    }

    public ValueTask<HttpClient> Get(string apiKey, string baseUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);

        if (!_lookups.TryGetValue(apiKey, out ClientLookup? lookup) || !string.Equals(lookup.BaseUrl, baseUrl, StringComparison.Ordinal))
        {
            Uri baseUri = baseUrl == _baseUrl
                ? _configuredUri ??= new Uri(baseUrl.EndsWith('/') ? baseUrl : $"{baseUrl}/", UriKind.Absolute)
                : new Uri(baseUrl.EndsWith('/') ? baseUrl : $"{baseUrl}/", UriKind.Absolute);
            string id = GetClientId(apiKey, baseUri);
            TrackClient(id);
            lookup = new ClientLookup(baseUrl, baseUri, id);
            _lookups.AddOrUpdate(apiKey, lookup);
        }

        return _httpClientCache.Get(lookup.Id,
            (apiKey, baseUri: lookup.BaseUri, provider: this), static state =>
            {
                string authHeaderValue = state.provider._authHeaderValueTemplate is null
                    ? "Zoho-oauthtoken " + state.apiKey
                    : state.provider._authHeaderValueTemplate.Replace("{token}", state.apiKey, StringComparison.Ordinal);

                return new HttpClientOptions
                {
                    BaseAddress = state.baseUri,
                    DefaultRequestHeaders = new Dictionary<string, string>
                    {
                        {state.provider._authHeaderName, authHeaderValue},
                    }
                };
            }, cancellationToken);
    }

    private string GetClientId(string apiKey, Uri baseUri)
    {
        string value = $"{apiKey}\0{baseUri}\0{_authHeaderName}\0{_authHeaderValueTemplate ?? _defaultTemplate}";

        return $"{_clientIdPrefix}:{XxHash3Util.Hash(value)}";
    }

    private void TrackClient(string id)
    {
        lock (_clientIdsLock)
        {
            if (_firstClientId is null)
                _firstClientId = id;
            else if (_firstClientId != id)
                (_otherClientIds ??= new HashSet<string>(StringComparer.Ordinal)).Add(id);
        }
    }

    private (string? First, string[] Others) SnapshotClientIds()
    {
        // Never hold the lock while calling the cache or awaiting cleanup.
        lock (_clientIdsLock)
            return (_firstClientId, _otherClientIds is null ? [] : [.. _otherClientIds]);
    }

    private static string CreateCacheKey()
    {
        Span<byte> bytes = stackalloc byte[16];
        Guid.NewGuid().TryWriteBytes(bytes);
        return System.Buffers.Text.Base64Url.EncodeToString(bytes);
    }

    public void Dispose()
    {
        (string? first, string[] others) = SnapshotClientIds();
        if (first is not null)
            _httpClientCache.RemoveSync(first);

        foreach (string clientId in others)
            _httpClientCache.RemoveSync(clientId);
    }

    public async ValueTask DisposeAsync()
    {
        (string? first, string[] others) = SnapshotClientIds();
        if (first is not null)
            await _httpClientCache.Remove(first);

        foreach (string clientId in others)
            await _httpClientCache.Remove(clientId);
    }
}
