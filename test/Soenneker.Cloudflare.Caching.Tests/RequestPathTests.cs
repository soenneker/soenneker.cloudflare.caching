using System;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;

namespace Soenneker.Cloudflare.Caching.Tests;

public sealed class RequestPathTests
{
    [Test]
    public void Builders_preserve_the_configured_base_url_and_path_parameters()
    {
        using var adapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider()) { BaseUrl = "https://example.invalid/custom" };

        Uri setting = CloudflareCachingUtil.BuildSetting(adapter, "abc-123", "browser_cache_ttl").ToGetRequestInformation().URI;
        if (setting.AbsoluteUri != "https://example.invalid/custom/zones/abc-123/settings/browser_cache_ttl")
            throw new InvalidOperationException($"Unexpected request URI {setting}");
    }
}
