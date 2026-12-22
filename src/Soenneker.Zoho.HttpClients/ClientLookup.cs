using System;

namespace Soenneker.Zoho.HttpClients;

// Publish the lookup atomically without extending the lifetime of the original credential.
internal sealed record ClientLookup(Uri BaseUri, string Id)
{
    // Keep at most two endpoints per live credential.
    public volatile ClientLookup? Alternate;

    public ClientLookup? Find(string baseUrl)
    {
        if (BaseUri.OriginalString == baseUrl || MatchesWithoutSlash(baseUrl))
            return this;

        ClientLookup? alternate = Alternate;
        return alternate is not null && (alternate.BaseUri.OriginalString == baseUrl || alternate.MatchesWithoutSlash(baseUrl)) ? alternate : null;
    }

    private bool MatchesWithoutSlash(string baseUrl)
    {
        string address = BaseUri.OriginalString;
        return address.Length == baseUrl.Length + 1 && !baseUrl.EndsWith('/') &&
               address.AsSpan(0, baseUrl.Length).SequenceEqual(baseUrl);
    }
}
