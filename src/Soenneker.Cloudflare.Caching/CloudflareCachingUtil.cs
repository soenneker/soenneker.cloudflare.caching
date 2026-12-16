using Microsoft.Extensions.Logging;
using Soenneker.Cloudflare.Caching.Abstract;
using Soenneker.Cloudflare.Caching.Models;
using Soenneker.Cloudflare.OpenApiClient;
using Soenneker.Cloudflare.OpenApiClient.Models;
using Soenneker.Cloudflare.OpenApiClient.Zones.Item.Settings;
using Soenneker.Cloudflare.Utils.Client.Abstract;
using Soenneker.Extensions.Task;
using Soenneker.Extensions.ValueTask;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.Cloudflare.Caching;

/// <inheritdoc cref="ICloudflareCachingUtil" />
public sealed class CloudflareCachingUtil : ICloudflareCachingUtil
{
    private readonly ILogger<CloudflareCachingUtil> _logger;
    private readonly ICloudflareClientUtil _client;

    public CloudflareCachingUtil(ILogger<CloudflareCachingUtil> logger, ICloudflareClientUtil client)
    {
        _logger = logger;
        _client = client;
    }

    public async ValueTask<CloudflareCacheSettings?> GetCacheSettings(string zoneId, CancellationToken cancellationToken = default)
    {
        try
        {
            SettingsRequestBuilder requests = await GetSettingsBuilder(zoneId, cancellationToken).NoSync();
            var settings = new CloudflareCacheSettings();

            // Each read owns a different property and handles failures independently.
            await Task.WhenAll(
                Read("browser_cache_ttl", "browser cache TTL setting", static (settings, response) =>
                {
                    if (response?.Result?.ZonesBrowserCacheTtl2 != null)
                    {
                        settings.BrowserCacheTtl = response.Result.ZonesBrowserCacheTtl2.Value;
                    }
                }),
                Read("sort_query_string_for_cache", "query string sort setting", static (settings, response) =>
                {
                    if (response?.Result?.ZonesSortQueryStringForCache2?.Value != null)
                    {
                        settings.QueryStringSort = Enum.Parse<ZonesSortQueryStringForCacheValue>(response.Result.ZonesSortQueryStringForCache2.Value.Value.ToString());
                    }
                }),
                Read("cache_level", "cache level setting", static (settings, response) =>
                {
                    if (response?.Result?.ZonesCacheLevel2 != null)
                    {
                        settings.CacheLevel = response.Result.ZonesCacheLevel2.Value is { } value ? Enum.Parse<ZonesCacheLevelValue>(value.ToString()) : null;
                    }
                }),
                Read("always_online", "always online setting", static (settings, response) =>
                {
                    if (response?.Result?.ZonesAlwaysOnline?.Value != null)
                    {
                        settings.AlwaysOnline = Enum.Parse<ZonesAlwaysOnlineValue>(response.Result.ZonesAlwaysOnline.Value.Value.ToString());
                    }
                }),
                Read("development_mode", "development mode setting", static (settings, response) =>
                {
                    if (response?.Result?.ZonesDevelopmentMode?.Value != null)
                    {
                        settings.DevelopmentMode = Enum.Parse<ZonesDevelopmentModeValue>(response.Result.ZonesDevelopmentMode.Value.Value.ToString());
                    }
                })).NoSync();

            async Task Read(string id, string description, Action<CloudflareCacheSettings, ZoneSettingsGetSingleSetting200Response?> assign)
            {
                try
                {
                    ZoneSettingsGetSingleSetting200Response? response = await requests[id].GetAsync(cancellationToken: cancellationToken).NoSync();
                    assign(settings, response);
                }
                catch (Exception ex)
                {
                    if (_logger.IsEnabled(LogLevel.Debug))
                        _logger.LogDebug(ex, "Could not get {Setting} for zone {ZoneId}", description, zoneId);
                }
            }

            return settings;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting cache settings for zone {ZoneId}", zoneId);
            return null;
        }
    }

    public async ValueTask<CloudflareCacheSettings?> UpdateCacheSettings(string zoneId, CloudflareCacheSettings settings,
        CancellationToken cancellationToken = default)
    {
        try
        {
            SettingsRequestBuilder requests = await GetSettingsBuilder(zoneId, cancellationToken).NoSync();
            // Update each setting individually instead of using the obsolete bulk PatchAsync
            var updateTasks = new List<Task>(5);
            
            // Update browser cache TTL.
            if (settings.BrowserCacheTtl.HasValue)
            {
                var browserCacheRequest = new ZonesZoneSettingsSingleRequest
                {
                    ZonesZoneSettingsSingleRequestOneOf2 = new ZonesZoneSettingsSingleRequestOneOf2
                    {
                        Value = new ZonesSettingValue
                        {
                            Integer = (int)settings.BrowserCacheTtl.Value
                        }
                    }
                };
                updateTasks.Add(requests["browser_cache_ttl"].PatchAsync(browserCacheRequest, cancellationToken: cancellationToken));
            }
            
            // Query string sorting uses the on/off wire enum.
            if (settings.QueryStringSort.HasValue)
            {
                var queryStringRequest = new ZonesZoneSettingsSingleRequest
                {
                    ZonesZoneSettingsSingleRequestOneOf2 = new ZonesZoneSettingsSingleRequestOneOf2
                    {
                        Value = new ZonesSettingValue
                        {
                            ZonesSortQueryStringForCacheValue = settings.QueryStringSort.Value
                        }
                    }
                };
                updateTasks.Add(requests["sort_query_string_for_cache"].PatchAsync(queryStringRequest, cancellationToken: cancellationToken));
            }
            
            // Update cache level.
            if (settings.CacheLevel.HasValue)
            {
                var cacheLevelRequest = new ZonesZoneSettingsSingleRequest
                {
                    ZonesZoneSettingsSingleRequestOneOf2 = new ZonesZoneSettingsSingleRequestOneOf2
                    {
                        Value = new ZonesSettingValue
                        {
                            ZonesCacheLevelValue = (ZonesCacheLevelValue)settings.CacheLevel.Value
                        }
                    }
                };
                updateTasks.Add(requests["cache_level"].PatchAsync(cacheLevelRequest, cancellationToken: cancellationToken));
            }
            
            // Update always online only when the caller supplied it.
            if (settings.AlwaysOnline.HasValue)
            {
                var alwaysOnlineRequest = new ZonesZoneSettingsSingleRequest
                {
                    ZonesZoneSettingsSingleRequestOneOf2 = new ZonesZoneSettingsSingleRequestOneOf2
                    {
                        Value = new ZonesSettingValue
                        {
                            ZonesAlwaysOnlineValue = settings.AlwaysOnline.Value
                        }
                    }
                };
                updateTasks.Add(requests["always_online"].PatchAsync(alwaysOnlineRequest, cancellationToken: cancellationToken));
            }
            
            // Update development mode only when the caller supplied it.
            if (settings.DevelopmentMode.HasValue)
            {
                var developmentModeRequest = new ZonesZoneSettingsSingleRequest
                {
                    ZonesZoneSettingsSingleRequestOneOf2 = new ZonesZoneSettingsSingleRequestOneOf2
                    {
                        Value = new ZonesSettingValue
                        {
                            ZonesDevelopmentModeValue = settings.DevelopmentMode.Value
                        }
                    }
                };
                updateTasks.Add(requests["development_mode"].PatchAsync(developmentModeRequest, cancellationToken: cancellationToken));
            }
            
            // Wait for all updates to complete
            if (updateTasks.Count > 0)
            {
                await Task.WhenAll(updateTasks).NoSync();
            }

            return await GetCacheSettings(zoneId, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating cache settings for zone {ZoneId}", zoneId);
            return null;
        }
    }

    public async ValueTask<bool> PurgeCache(string zoneId, List<string> urls, CancellationToken cancellationToken = default)
    {
        try
        {
            CloudflareOpenApiClient client = await _client.Get(cancellationToken).NoSync();
            var request = new ZoneEnvironmentInvalidateRequest
            {
                CachePurgeSingleFile = new CachePurgeSingleFile
                {
                    Files = urls
                }
            };

            CachePurgeApiResponseSingleId? response = await client.Zones[zoneId].Purge_cache.PostAsync(request, cancellationToken: cancellationToken).NoSync();
            return response?.Result?.Id != null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error purging cache for zone {ZoneId}", zoneId);
            return false;
        }
    }

    public async ValueTask<bool> PurgeCacheByHostname(string zoneId, List<string> hostnames, CancellationToken cancellationToken = default)
    {
        try
        {
            CloudflareOpenApiClient client = await _client.Get(cancellationToken).NoSync();

            var request = new ZoneEnvironmentInvalidateRequest
            {
                CachePurgeFlexPurgeByHostnames = new CachePurgeFlexPurgeByHostnames
                {
                    Hosts = hostnames
                }
            };

            CachePurgeApiResponseSingleId? response = await client.Zones[zoneId].Purge_cache.PostAsync(request, cancellationToken: cancellationToken).NoSync();
            return response?.Success == true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error purging cache by hostname for zone {ZoneId}", zoneId);
            return false;
        }
    }

    public async ValueTask<bool> PurgeCacheByTags(string zoneId, List<string> tags, CancellationToken cancellationToken = default)
    {
        try
        {
            CloudflareOpenApiClient client = await _client.Get(cancellationToken).NoSync();

            var request = new ZoneEnvironmentInvalidateRequest
            {
                CachePurgeFlexPurgeByTags = new CachePurgeFlexPurgeByTags
                {
                    Tags = tags
                }
            };

            CachePurgeApiResponseSingleId? response = await client.Zones[zoneId].Purge_cache.PostAsync(request, cancellationToken: cancellationToken).NoSync();
            return response?.Success == true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error purging cache by tags for zone {ZoneId}", zoneId);
            return false;
        }
    }

    public async ValueTask<bool> PurgeCacheByPrefixes(string zoneId, List<string> prefixes, CancellationToken cancellationToken = default)
    {
        try
        {
            CloudflareOpenApiClient client = await _client.Get(cancellationToken).NoSync();

            var request = new ZoneEnvironmentInvalidateRequest
            {
                CachePurgeFlexPurgeByPrefixes = new CachePurgeFlexPurgeByPrefixes
                {
                    Prefixes = prefixes
                }
            };

            CachePurgeApiResponseSingleId? response = await client.Zones[zoneId].Purge_cache.PostAsync(request, cancellationToken: cancellationToken).NoSync();
            return response?.Success == true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error purging cache by prefixes for zone {ZoneId}", zoneId);
            return false;
        }
    }

    public ValueTask<bool> PurgeEverything(string zoneId, CancellationToken cancellationToken = default) =>
        PurgeEverythingCore(zoneId, null, cancellationToken);

    public ValueTask<bool> PurgeEverything(string zoneId, string apiKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        return PurgeEverythingCore(zoneId, apiKey, cancellationToken);
    }

    private async ValueTask<bool> PurgeEverythingCore(string zoneId, string? apiKey, CancellationToken cancellationToken)
    {
        try
        {
            CloudflareOpenApiClient client = apiKey == null
                ? await _client.Get(cancellationToken).NoSync()
                : await _client.Get(apiKey, cancellationToken).NoSync();
            var request = new ZoneEnvironmentInvalidateRequest
            {
                CachePurgeEverything = new CachePurgeEverything
                {
                    PurgeEverything = true
                }
            };

            CachePurgeApiResponseSingleId? response = await client.Zones[zoneId].Purge_cache.PostAsync(request, cancellationToken: cancellationToken).NoSync();
            return response?.Success == true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error purging everything for zone {ZoneId}", zoneId);
            return false;
        }
    }

    public async ValueTask<SmartTieredCacheGetSmartTieredCacheSetting200Response?> GetSmartTieredCache(string zoneId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            CloudflareOpenApiClient client = await _client.Get(cancellationToken).NoSync();
            return await client.Zones[zoneId].Cache.Tiered_cache_smart_topology_enable.GetAsync(cancellationToken: cancellationToken).NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting smart tiered cache for zone {ZoneId}", zoneId);
            return null;
        }
    }

    public async ValueTask<SmartTieredCachePatchSmartTieredCacheSetting200Response?> UpdateSmartTieredCache(string zoneId, bool enabled,
        CancellationToken cancellationToken = default)
    {
        try
        {
            CloudflareOpenApiClient client = await _client.Get(cancellationToken).NoSync();
            var request = new CacheSettingsSmartTieredCachePatch
            {
                Value = enabled ? CacheSettingsSmartTieredCachePatchValue.On : CacheSettingsSmartTieredCachePatchValue.Off
            };

            return await client.Zones[zoneId].Cache.Tiered_cache_smart_topology_enable.PatchAsync(request, cancellationToken: cancellationToken).NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating smart tiered cache for zone {ZoneId}", zoneId);
            return null;
        }
    }

    public ValueTask<SmartTieredCachePatchSmartTieredCacheSetting200Response?> EnableSmartTieredCache(string zoneId,
        CancellationToken cancellationToken = default)
    {
        return UpdateSmartTieredCache(zoneId, true, cancellationToken);
    }

    public ValueTask<SmartTieredCachePatchSmartTieredCacheSetting200Response?> DisableSmartTieredCache(string zoneId,
        CancellationToken cancellationToken = default)
    {
        return UpdateSmartTieredCache(zoneId, false, cancellationToken);
    }

    public async ValueTask<ZoneSettingsGetSingleSetting200Response?> GetCrawlerHints(string zoneId, CancellationToken cancellationToken = default)
    {
        try
        {
            SettingsRequestBuilder requests = await GetSettingsBuilder(zoneId, cancellationToken).NoSync();
            return await requests["crawler_hints"].GetAsync(cancellationToken: cancellationToken).NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting crawler hints for zone {ZoneId}", zoneId);
            return null;
        }
    }

    public async ValueTask<ZoneSettingsEditSingleSetting200Response?> UpdateCrawlerHints(string zoneId, bool enabled, CancellationToken cancellationToken = default)
    {
        try
        {
            SettingsRequestBuilder requests = await GetSettingsBuilder(zoneId, cancellationToken).NoSync();

            var request = new ZonesZoneSettingsSingleRequest
            {
                ZonesZoneSettingsSingleRequestOneOf1 = new ZonesZoneSettingsSingleRequestOneOf1
                {
                    Enabled = enabled
                }
            };

            return await requests["crawler_hints"].PatchAsync(request, cancellationToken: cancellationToken).NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating crawler hints for zone {ZoneId}", zoneId);
            return null;
        }
    }

    public ValueTask<ZoneSettingsEditSingleSetting200Response?> EnableCrawlerHints(string zoneId,
        CancellationToken cancellationToken = default)
    {
        return UpdateCrawlerHints(zoneId, true, cancellationToken);
    }

    public ValueTask<ZoneSettingsEditSingleSetting200Response?> DisableCrawlerHints(string zoneId,
        CancellationToken cancellationToken = default)
    {
        return UpdateCrawlerHints(zoneId, false, cancellationToken);
    }

    public async ValueTask<ZoneSettingsGetSingleSetting200Response?> GetAlwaysOnline(string zoneId, CancellationToken cancellationToken = default)
    {
        try
        {
            SettingsRequestBuilder requests = await GetSettingsBuilder(zoneId, cancellationToken).NoSync();
            return await requests["always_online"].GetAsync(cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting always online for zone {ZoneId}", zoneId);
            return null;
        }
    }

    public async ValueTask<ZoneSettingsEditSingleSetting200Response?> UpdateAlwaysOnline(string zoneId, bool enabled,
        CancellationToken cancellationToken = default)
    {
        try
        {
            SettingsRequestBuilder requests = await GetSettingsBuilder(zoneId, cancellationToken).NoSync();

            var request = new ZonesZoneSettingsSingleRequest
            {
                ZonesZoneSettingsSingleRequestOneOf1 = new ZonesZoneSettingsSingleRequestOneOf1
                {
                    Enabled = enabled
                }
            };

            return await requests["always_online"].PatchAsync(request, cancellationToken: cancellationToken).NoSync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating always online for zone {ZoneId}", zoneId);
            return null;
        }
    }

    public ValueTask<ZoneSettingsEditSingleSetting200Response?> EnableAlwaysOnline(string zoneId,
        CancellationToken cancellationToken = default)
    {
        return UpdateAlwaysOnline(zoneId, true, cancellationToken);
    }

    public ValueTask<ZoneSettingsEditSingleSetting200Response?> DisableAlwaysOnline(string zoneId,
        CancellationToken cancellationToken = default)
    {
        return UpdateAlwaysOnline(zoneId, false, cancellationToken);
    }

    private async ValueTask<SettingsRequestBuilder> GetSettingsBuilder(string zoneId, CancellationToken cancellationToken)
    {
        // Cloudflare deprecated bulk settings access. Keep using the individual setting endpoints.
        var adapter = await _client.GetRequestAdapter(cancellationToken).NoSync();
        string baseUrl = adapter.BaseUrl ?? throw new InvalidOperationException("The Cloudflare request adapter has no base URL.");
        return new SettingsRequestBuilder(new Dictionary<string, object> { ["baseurl"] = baseUrl, ["zoneId"] = zoneId }, adapter);
    }
}
