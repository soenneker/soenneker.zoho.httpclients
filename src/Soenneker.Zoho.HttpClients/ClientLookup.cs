using System;

namespace Soenneker.Zoho.HttpClients;

// Publish the lookup atomically without extending the lifetime of the original credential.
internal sealed record ClientLookup(WeakReference<string> Key, string BaseUrl, Uri BaseUri, string Id);
