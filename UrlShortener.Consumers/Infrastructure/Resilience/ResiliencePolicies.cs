using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace UrlShortener.Consumers.Infrastructure.Resilience;

/// <summary>
/// Centralized resilience policies using Polly for retry, circuit breaker, and timeout
/// </summary>
public static class ResiliencePolicies
{
    /// <summary>
    /// Exponential backoff retry policy for database operations
    /// Retries: 3 times with exponential backoff (2^retry * 100ms)
    /// </summary>
    public static AsyncRetryPolicy CreateDatabaseRetryPolicy(ILogger logger)
    {
        return Policy
            .Handle<Exception>(ex => IsTransientDatabaseError(ex))
            .WaitAndRetryAsync(
                retryCount: 3,
                sleepDurationProvider: retryAttempt =>
                    TimeSpan.FromMilliseconds(Math.Pow(2, retryAttempt) * 100),
                onRetry: (exception, timeSpan, retryCount, context) =>
                {
                    logger.LogWarning(
                        exception,
                        "Database operation failed. Retry {RetryCount} after {Delay}ms. Context: {Context}",
                        retryCount,
                        timeSpan.TotalMilliseconds,
                        context.OperationKey);
                });
    }

    /// <summary>
    /// Circuit breaker for database operations
    /// Opens after 5 consecutive failures, stays open for 30 seconds
    /// </summary>
    public static AsyncCircuitBreakerPolicy CreateDatabaseCircuitBreakerPolicy(ILogger logger)
    {
        return Policy
            .Handle<Exception>(ex => IsTransientDatabaseError(ex))
            .CircuitBreakerAsync(
                exceptionsAllowedBeforeBreaking: 5,
                durationOfBreak: TimeSpan.FromSeconds(30),
                onBreak: (exception, duration) =>
                {
                    logger.LogError(
                        exception,
                        "Database circuit breaker opened for {Duration}s",
                        duration.TotalSeconds);
                },
                onReset: () =>
                {
                    logger.LogInformation("Database circuit breaker reset");
                },
                onHalfOpen: () =>
                {
                    logger.LogInformation("Database circuit breaker half-open, testing...");
                });
    }

    /// <summary>
    /// Exponential backoff retry policy for RabbitMQ operations
    /// Retries: 5 times with exponential backoff + jitter
    /// </summary>
    public static AsyncRetryPolicy CreateRabbitMqRetryPolicy(ILogger logger)
    {
        var jitterer = new Random();

        return Policy
            .Handle<Exception>(ex => IsTransientMessagingError(ex))
            .WaitAndRetryAsync(
                retryCount: 5,
                sleepDurationProvider: retryAttempt =>
                {
                    // Exponential backoff with jitter: 2^retry * 200ms + random(0-100ms)
                    var exponentialDelay = TimeSpan.FromMilliseconds(Math.Pow(2, retryAttempt) * 200);
                    var jitter = TimeSpan.FromMilliseconds(jitterer.Next(0, 100));
                    return exponentialDelay + jitter;
                },
                onRetry: (exception, timeSpan, retryCount, context) =>
                {
                    logger.LogWarning(
                        exception,
                        "RabbitMQ operation failed. Retry {RetryCount} after {Delay}ms",
                        retryCount,
                        timeSpan.TotalMilliseconds);
                });
    }

    /// <summary>
    /// Circuit breaker for RabbitMQ operations
    /// Opens after 10 consecutive failures, stays open for 60 seconds
    /// </summary>
    public static AsyncCircuitBreakerPolicy CreateRabbitMqCircuitBreakerPolicy(ILogger logger)
    {
        return Policy
            .Handle<Exception>(ex => IsTransientMessagingError(ex))
            .CircuitBreakerAsync(
                exceptionsAllowedBeforeBreaking: 10,
                durationOfBreak: TimeSpan.FromSeconds(60),
                onBreak: (exception, duration) =>
                {
                    logger.LogError(
                        exception,
                        "RabbitMQ circuit breaker opened for {Duration}s",
                        duration.TotalSeconds);
                },
                onReset: () =>
                {
                    logger.LogInformation("RabbitMQ circuit breaker reset");
                },
                onHalfOpen: () =>
                {
                    logger.LogInformation("RabbitMQ circuit breaker half-open, testing...");
                });
    }

    /// <summary>
    /// Timeout policy for HTTP operations
    /// </summary>
    public static AsyncTimeoutPolicy CreateTimeoutPolicy(TimeSpan timeout)
    {
        return Policy.TimeoutAsync(timeout, TimeoutStrategy.Optimistic);
    }

    /// <summary>
    /// Combined policy: Retry -> Circuit Breaker -> Timeout
    /// Recommended for critical operations
    /// </summary>
    public static IAsyncPolicy CreateDatabaseResiliencePolicy(ILogger logger)
    {
        var retry = CreateDatabaseRetryPolicy(logger);
        var circuitBreaker = CreateDatabaseCircuitBreakerPolicy(logger);
        var timeout = CreateTimeoutPolicy(TimeSpan.FromSeconds(10));

        return Policy.WrapAsync(retry, circuitBreaker, timeout);
    }

    /// <summary>
    /// Combined policy for messaging operations
    /// </summary>
    public static IAsyncPolicy CreateMessagingResiliencePolicy(ILogger logger)
    {
        var retry = CreateRabbitMqRetryPolicy(logger);
        var circuitBreaker = CreateRabbitMqCircuitBreakerPolicy(logger);
        var timeout = CreateTimeoutPolicy(TimeSpan.FromSeconds(5));

        return Policy.WrapAsync(retry, circuitBreaker, timeout);
    }

    /// <summary>
    /// Fallback policy that executes a fallback action on failure
    /// </summary>
    public static AsyncFallbackPolicy<T> CreateFallbackPolicy<T>(
        Func<CancellationToken, Task<T>> fallbackAction,
        ILogger logger)
    {
        return Policy<T>
            .Handle<Exception>()
            .FallbackAsync(
                fallbackAction: fallbackAction,
                onFallbackAsync: (result, context) =>
                {
                    logger.LogWarning(
                        result.Exception,
                        "Executing fallback for operation: {Operation}",
                        context.OperationKey);
                    return Task.CompletedTask;
                });
    }

    // Helper methods to identify transient errors

    private static bool IsTransientDatabaseError(Exception ex)
    {
        return ex switch
        {
            TimeoutException => true,
            System.Data.Common.DbException dbEx => IsTransientDbException(dbEx),
            Microsoft.EntityFrameworkCore.DbUpdateException => true,
            _ => false
        };
    }

    private static bool IsTransientDbException(System.Data.Common.DbException ex)
    {
        // PostgreSQL transient error codes
        var transientErrorCodes = new[]
        {
            "40001", // serialization_failure
            "40P01", // deadlock_detected
            "08000", // connection_exception
            "08003", // connection_does_not_exist
            "08006", // connection_failure
            "57P03", // cannot_connect_now
        };

        return transientErrorCodes.Any(code =>
            ex.Message.Contains(code, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsTransientMessagingError(Exception ex)
    {
        var exceptionType = ex.GetType().Name;

        return exceptionType switch
        {
            "BrokerUnreachableException" => true,
            "OperationInterruptedException" => true,
            "AlreadyClosedException" => true,
            "TimeoutException" => true,
            "IOException" => true,
            "SocketException" => true,
            _ => false
        };
    }
}
