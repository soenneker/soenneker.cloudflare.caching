using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions;
using Soenneker.Cloudflare.Caching.Abstract;
using Soenneker.Cloudflare.Caching.Models;
using Soenneker.Cloudflare.OpenApiClient;
using Soenneker.Cloudflare.OpenApiClient.Models;
using Soenneker.Cloudflare.OpenApiClient.Zones.Item.Settings.Item;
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
    private static readonly Action<ILogger, string?, string?, Exception?> _logGetCacheSettingsDebug =
        LoggerMessage.Define<string?, string?>(LogLevel.Debug, default, "Could not get {Setting} for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logGetCacheSettingsFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error getting cache settings for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logUpdateCacheSettingsFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error updating cache settings for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logPurgeCacheFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error purging cache for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logPurgeCacheByHostnameFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error purging cache by hostname for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logPurgeCacheByTagsFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error purging cache by tags for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logPurgeCacheByPrefixesFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error purging cache by prefixes for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logPurgeEverythingCoreFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error purging everything for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logGetSmartTieredCacheFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error getting smart tiered cache for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logUpdateSmartTieredCacheFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error updating smart tiered cache for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logGetCrawlerHintsFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error getting crawler hints for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logUpdateCrawlerHintsFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error updating crawler hints for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logGetAlwaysOnlineFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error getting always online for zone {ZoneId}");

    private static readonly Action<ILogger, string?, Exception?> _logUpdateAlwaysOnlineFailed =
        LoggerMessage.Define<string?>(LogLevel.Error, default, "Error updating always online for zone {ZoneId}");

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
            IRequestAdapter adapter = await _client.GetRequestAdapter(cancellationToken).NoSync();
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
                    settings.QueryStringSort = response?.Result?.ZonesSortQueryStringForCache2?.Value switch
                    {
                        ZonesSortQueryStringForCache2Value.On => ZonesSortQueryStringForCacheValue.On,
                        ZonesSortQueryStringForCache2Value.Off => ZonesSortQueryStringForCacheValue.Off,
                        null => null,
                        { } other => Enum.Parse<ZonesSortQueryStringForCacheValue>(other.ToString())
                    };
                }),
                Read("cache_level", "cache level setting", static (settings, response) =>
                {
                    settings.CacheLevel = response?.Result?.ZonesCacheLevel2?.Value switch
                    {
                        ZonesCacheLevel2Value.Aggressive => ZonesCacheLevelValue.Aggressive,
                        ZonesCacheLevel2Value.Basic => ZonesCacheLevelValue.Basic,
                        ZonesCacheLevel2Value.Simplified => ZonesCacheLevelValue.Simplified,
                        null => null,
                        { } other => Enum.Parse<ZonesCacheLevelValue>(other.ToString())
                    };
                }),
                Read("always_online", "always online setting", static (settings, response) =>
                {
                    settings.AlwaysOnline = response?.Result?.ZonesAlwaysOnline?.Value switch
                    {
                        ZonesAlwaysOnlineValueComposed.On => ZonesAlwaysOnlineValue.On,
                        ZonesAlwaysOnlineValueComposed.Off => ZonesAlwaysOnlineValue.Off,
                        null => null,
                        { } other => Enum.Parse<ZonesAlwaysOnlineValue>(other.ToString())
                    };
                }),
                Read("development_mode", "development mode setting", static (settings, response) =>
                {
                    settings.DevelopmentMode = response?.Result?.ZonesDevelopmentMode?.Value switch
                    {
                        ZonesDevelopmentModeValueComposed.On => ZonesDevelopmentModeValue.On,
                        ZonesDevelopmentModeValueComposed.Off => ZonesDevelopmentModeValue.Off,
                        null => null,
                        { } other => Enum.Parse<ZonesDevelopmentModeValue>(other.ToString())
                    };
                })).NoSync();

            async Task Read(string id, string description, Action<CloudflareCacheSettings, ZoneSettingsGetSingleSetting200Response?> assign)
            {
                try
                {
                    ZoneSettingsGetSingleSetting200Response? response = await BuildSetting(adapter, zoneId, id).GetAsync(cancellationToken: cancellationToken).NoSync();
                    assign(settings, response);
                }
                catch (Exception ex)
                {
                    _logGetCacheSettingsDebug(_logger, description, zoneId, ex);
                }
            }

            return settings;
        }
        catch (Exception ex)
        {
            _logGetCacheSettingsFailed(_logger, zoneId, ex);
            return null;
        }
    }

    public async ValueTask<CloudflareCacheSettings?> UpdateCacheSettings(string zoneId, CloudflareCacheSettings settings,
        CancellationToken cancellationToken = default)
    {
        try
        {
            IRequestAdapter adapter = await _client.GetRequestAdapter(cancellationToken).NoSync();
            // Update each setting individually instead of using the obsolete bulk PatchAsync
            Task? first = null;
            Task[]? updates = null;
            int count = 0;

            void Add(Task task)
            {
                if (first is null)
                    first = task;
                else
                {
                    if (updates is null)
                    {
                        updates = new Task[5];
                        updates[count++] = first;
                    }

                    updates[count++] = task;
                }
            }
            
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
                Add(BuildSetting(adapter, zoneId, "browser_cache_ttl").PatchAsync(browserCacheRequest, cancellationToken: cancellationToken));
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
                Add(BuildSetting(adapter, zoneId, "sort_query_string_for_cache").PatchAsync(queryStringRequest, cancellationToken: cancellationToken));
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
                Add(BuildSetting(adapter, zoneId, "cache_level").PatchAsync(cacheLevelRequest, cancellationToken: cancellationToken));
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
                Add(BuildSetting(adapter, zoneId, "always_online").PatchAsync(alwaysOnlineRequest, cancellationToken: cancellationToken));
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
                Add(BuildSetting(adapter, zoneId, "development_mode").PatchAsync(developmentModeRequest, cancellationToken: cancellationToken));
            }
            
            if (first is not null)
                await (updates is null ? first : Task.WhenAll(updates.AsSpan(0, count))).NoSync();

            return await GetCacheSettings(zoneId, cancellationToken);
        }
        catch (Exception ex)
        {
            _logUpdateCacheSettingsFailed(_logger, zoneId, ex);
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
            _logPurgeCacheFailed(_logger, zoneId, ex);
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
            _logPurgeCacheByHostnameFailed(_logger, zoneId, ex);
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
            _logPurgeCacheByTagsFailed(_logger, zoneId, ex);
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
            _logPurgeCacheByPrefixesFailed(_logger, zoneId, ex);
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
            _logPurgeEverythingCoreFailed(_logger, zoneId, ex);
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
            _logGetSmartTieredCacheFailed(_logger, zoneId, ex);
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
            _logUpdateSmartTieredCacheFailed(_logger, zoneId, ex);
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
            IRequestAdapter adapter = await _client.GetRequestAdapter(cancellationToken).NoSync();
            return await BuildSetting(adapter, zoneId, "crawler_hints").GetAsync(cancellationToken: cancellationToken).NoSync();
        }
        catch (Exception ex)
        {
            _logGetCrawlerHintsFailed(_logger, zoneId, ex);
            return null;
        }
    }

    public async ValueTask<ZoneSettingsEditSingleSetting200Response?> UpdateCrawlerHints(string zoneId, bool enabled, CancellationToken cancellationToken = default)
    {
        try
        {
            IRequestAdapter adapter = await _client.GetRequestAdapter(cancellationToken).NoSync();

            var request = new ZonesZoneSettingsSingleRequest
            {
                ZonesZoneSettingsSingleRequestOneOf1 = new ZonesZoneSettingsSingleRequestOneOf1
                {
                    Enabled = enabled
                }
            };

            return await BuildSetting(adapter, zoneId, "crawler_hints").PatchAsync(request, cancellationToken: cancellationToken).NoSync();
        }
        catch (Exception ex)
        {
            _logUpdateCrawlerHintsFailed(_logger, zoneId, ex);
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
            IRequestAdapter adapter = await _client.GetRequestAdapter(cancellationToken).NoSync();
            return await BuildSetting(adapter, zoneId, "always_online").GetAsync(cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logGetAlwaysOnlineFailed(_logger, zoneId, ex);
            return null;
        }
    }

    public async ValueTask<ZoneSettingsEditSingleSetting200Response?> UpdateAlwaysOnline(string zoneId, bool enabled,
        CancellationToken cancellationToken = default)
    {
        try
        {
            IRequestAdapter adapter = await _client.GetRequestAdapter(cancellationToken).NoSync();

            var request = new ZonesZoneSettingsSingleRequest
            {
                ZonesZoneSettingsSingleRequestOneOf1 = new ZonesZoneSettingsSingleRequestOneOf1
                {
                    Enabled = enabled
                }
            };

            return await BuildSetting(adapter, zoneId, "always_online").PatchAsync(request, cancellationToken: cancellationToken).NoSync();
        }
        catch (Exception ex)
        {
            _logUpdateAlwaysOnlineFailed(_logger, zoneId, ex);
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

    internal static WithSettingItemRequestBuilder BuildSetting(IRequestAdapter adapter, string zoneId, string settingId)
    {
        string baseUrl = adapter.BaseUrl ?? throw new InvalidOperationException("The Cloudflare request adapter has no base URL.");
        return new WithSettingItemRequestBuilder(new Dictionary<string, object> { ["baseurl"] = baseUrl, ["zoneId"] = zoneId, ["settingId"] = settingId }, adapter);
    }
}
