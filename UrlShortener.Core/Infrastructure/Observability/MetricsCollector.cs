using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace UrlShortener.Core.Infrastructure.Observability;

/// <summary>
/// Centralized metrics collector for URL Shortener application.
/// Provides business metrics and operational metrics using .NET Meter API.
/// </summary>
public class MetricsCollector : IDisposable
{
    private readonly Meter _meter;

    // Business Metrics - URL Operations
    private readonly Counter<long> _urlCreatedCounter;
    private readonly Counter<long> _urlRedirectCounter;
    private readonly Counter<long> _urlNotFoundCounter;

    // Performance Metrics
    private readonly Histogram<double> _redirectLatency;
    private readonly Histogram<double> _createUrlLatency;

    // Cache Metrics
    private readonly Counter<long> _cacheHitCounter;
    private readonly Counter<long> _cacheMissCounter;
    private readonly Histogram<double> _cacheOperationDuration;

    // Database Metrics
    private readonly Counter<long> _dbQueryCounter;
    private readonly Histogram<double> _dbQueryDuration;
    private readonly Counter<long> _dbErrorCounter;

    // RabbitMQ Metrics
    private readonly Counter<long> _eventPublishedCounter;
    private readonly Counter<long> _eventPublishFailedCounter;
    private readonly Histogram<double> _eventPublishDuration;

    // Resilience Metrics
    private readonly Counter<long> _retryCounter;
    private readonly Counter<long> _circuitBreakerOpenCounter;
    private readonly Counter<long> _fallbackExecutedCounter;

    public MetricsCollector(IMeterFactory meterFactory)
    {
        _meter = meterFactory.Create("UrlShortener.Core");

        // Initialize business metrics
        _urlCreatedCounter = _meter.CreateCounter<long>(
            "urlshortener.urls.created",
            unit: "{url}",
            description: "Total number of shortened URLs created");

        _urlRedirectCounter = _meter.CreateCounter<long>(
            "urlshortener.urls.redirected",
            unit: "{redirect}",
            description: "Total number of successful URL redirects");

        _urlNotFoundCounter = _meter.CreateCounter<long>(
            "urlshortener.urls.not_found",
            unit: "{request}",
            description: "Total number of URL not found errors");

        // Performance metrics
        _redirectLatency = _meter.CreateHistogram<double>(
            "urlshortener.redirect.duration",
            unit: "ms",
            description: "Duration of URL redirect operations");

        _createUrlLatency = _meter.CreateHistogram<double>(
            "urlshortener.create.duration",
            unit: "ms",
            description: "Duration of URL creation operations");

        // Cache metrics
        _cacheHitCounter = _meter.CreateCounter<long>(
            "urlshortener.cache.hits",
            unit: "{hit}",
            description: "Number of cache hits");

        _cacheMissCounter = _meter.CreateCounter<long>(
            "urlshortener.cache.misses",
            unit: "{miss}",
            description: "Number of cache misses");

        _cacheOperationDuration = _meter.CreateHistogram<double>(
            "urlshortener.cache.operation.duration",
            unit: "ms",
            description: "Duration of cache operations");

        // Database metrics
        _dbQueryCounter = _meter.CreateCounter<long>(
            "urlshortener.db.queries",
            unit: "{query}",
            description: "Total number of database queries");

        _dbQueryDuration = _meter.CreateHistogram<double>(
            "urlshortener.db.query.duration",
            unit: "ms",
            description: "Duration of database queries");

        _dbErrorCounter = _meter.CreateCounter<long>(
            "urlshortener.db.errors",
            unit: "{error}",
            description: "Total number of database errors");

        // RabbitMQ metrics
        _eventPublishedCounter = _meter.CreateCounter<long>(
            "urlshortener.events.published",
            unit: "{event}",
            description: "Total number of events published to RabbitMQ");

        _eventPublishFailedCounter = _meter.CreateCounter<long>(
            "urlshortener.events.publish_failed",
            unit: "{failure}",
            description: "Total number of failed event publishes");

        _eventPublishDuration = _meter.CreateHistogram<double>(
            "urlshortener.events.publish.duration",
            unit: "ms",
            description: "Duration of event publish operations");

        // Resilience metrics
        _retryCounter = _meter.CreateCounter<long>(
            "urlshortener.resilience.retries",
            unit: "{retry}",
            description: "Total number of retry attempts");

        _circuitBreakerOpenCounter = _meter.CreateCounter<long>(
            "urlshortener.resilience.circuit_breaker.opened",
            unit: "{event}",
            description: "Number of times circuit breaker opened");

        _fallbackExecutedCounter = _meter.CreateCounter<long>(
            "urlshortener.resilience.fallback.executed",
            unit: "{execution}",
            description: "Number of times fallback was executed");
    }

    #region Business Metrics

    public void RecordUrlCreated(string? userId = null)
    {
        var tags = new TagList();
        if (!string.IsNullOrEmpty(userId))
        {
            tags.Add("user_id", userId);
        }
        _urlCreatedCounter.Add(1, tags);
    }

    public void RecordUrlRedirect(string hash, string source = "cache")
    {
        _urlRedirectCounter.Add(1, new TagList
        {
            { "hash", hash },
            { "source", source }
        });
    }

    public void RecordUrlNotFound(string hash)
    {
        _urlNotFoundCounter.Add(1, new TagList { { "hash", hash } });
    }

    #endregion

    #region Performance Metrics

    public void RecordRedirectLatency(double durationMs, bool cacheHit)
    {
        _redirectLatency.Record(durationMs, new TagList
        {
            { "cache_hit", cacheHit.ToString().ToLower() }
        });
    }

    public void RecordCreateUrlLatency(double durationMs, bool success)
    {
        _createUrlLatency.Record(durationMs, new TagList
        {
            { "success", success.ToString().ToLower() }
        });
    }

    #endregion

    #region Cache Metrics

    public void RecordCacheHit(string key)
    {
        _cacheHitCounter.Add(1, new TagList { { "operation", "get" } });
    }

    public void RecordCacheMiss(string key)
    {
        _cacheMissCounter.Add(1, new TagList { { "operation", "get" } });
    }

    public void RecordCacheOperation(string operation, double durationMs, bool success)
    {
        _cacheOperationDuration.Record(durationMs, new TagList
        {
            { "operation", operation },
            { "success", success.ToString().ToLower() }
        });
    }

    #endregion

    #region Database Metrics

    public void RecordDbQuery(string operation, double durationMs, bool success)
    {
        _dbQueryCounter.Add(1, new TagList
        {
            { "operation", operation },
            { "success", success.ToString().ToLower() }
        });

        _dbQueryDuration.Record(durationMs, new TagList
        {
            { "operation", operation }
        });

        if (!success)
        {
            _dbErrorCounter.Add(1, new TagList { { "operation", operation } });
        }
    }

    #endregion

    #region RabbitMQ Metrics

    public void RecordEventPublished(string eventType, double durationMs)
    {
        _eventPublishedCounter.Add(1, new TagList { { "event_type", eventType } });
        _eventPublishDuration.Record(durationMs, new TagList { { "event_type", eventType } });
    }

    public void RecordEventPublishFailed(string eventType, string reason)
    {
        _eventPublishFailedCounter.Add(1, new TagList
        {
            { "event_type", eventType },
            { "reason", reason }
        });
    }

    #endregion

    #region Resilience Metrics

    public void RecordRetry(string operation, int attemptNumber)
    {
        _retryCounter.Add(1, new TagList
        {
            { "operation", operation },
            { "attempt", attemptNumber.ToString() }
        });
    }

    public void RecordCircuitBreakerOpened(string resource)
    {
        _circuitBreakerOpenCounter.Add(1, new TagList { { "resource", resource } });
    }

    public void RecordFallbackExecuted(string operation, string reason)
    {
        _fallbackExecutedCounter.Add(1, new TagList
        {
            { "operation", operation },
            { "reason", reason }
        });
    }

    #endregion

    public void Dispose()
    {
        _meter?.Dispose();
    }
}
