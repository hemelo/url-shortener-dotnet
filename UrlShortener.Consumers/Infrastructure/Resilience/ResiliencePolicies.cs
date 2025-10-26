using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace UrlShortener.Consumers.Infrastructure.Resilience;

/// <summary>
/// Centralized resilience policies using Polly v8 for retry, circuit breaker, and timeout
/// </summary>
public static class ResiliencePolicies
{
    /// <summary>
    /// Exponential backoff retry policy for database operations
    /// Retries: 3 times with exponential backoff (2^retry * 100ms)
    /// </summary>
    public static ResiliencePipeline CreateDatabaseRetryPolicy(ILogger logger)
    {
        return new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(IsTransientDatabaseError),
                MaxRetryAttempts = 3,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromMilliseconds(100),
                OnRetry = args =>
                {
                    logger.LogWarning(
                        args.Outcome.Exception,
                        "Database operation failed. Retry {RetryCount} after {Delay}ms",
                        args.AttemptNumber,
                        args.RetryDelay.TotalMilliseconds);
                    return ValueTask.CompletedTask;
                }
            })
            .Build();
    }

    /// <summary>
    /// Circuit breaker for database operations
    /// Opens after 5 consecutive failures, stays open for 30 seconds
    /// </summary>
    public static ResiliencePipeline CreateDatabaseCircuitBreakerPolicy(ILogger logger)
    {
        return new ResiliencePipelineBuilder()
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(IsTransientDatabaseError),
                FailureRatio = 1.0,
                MinimumThroughput = 5,
                BreakDuration = TimeSpan.FromSeconds(30),
                OnOpened = args =>
                {
                    logger.LogError(
                        args.Outcome.Exception,
                        "Database circuit breaker opened for {Duration}s",
                        args.BreakDuration.TotalSeconds);
                    return ValueTask.CompletedTask;
                },
                OnClosed = args =>
                {
                    logger.LogInformation("Database circuit breaker reset");
                    return ValueTask.CompletedTask;
                },
                OnHalfOpened = args =>
                {
                    logger.LogInformation("Database circuit breaker half-open, testing...");
                    return ValueTask.CompletedTask;
                }
            })
            .Build();
    }

    /// <summary>
    /// Exponential backoff retry policy for RabbitMQ operations
    /// Retries: 5 times with exponential backoff + jitter
    /// </summary>
    public static ResiliencePipeline CreateRabbitMqRetryPolicy(ILogger logger)
    {
        return new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(IsTransientMessagingError),
                MaxRetryAttempts = 5,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromMilliseconds(200),
                UseJitter = true,
                OnRetry = args =>
                {
                    logger.LogWarning(
                        args.Outcome.Exception,
                        "RabbitMQ operation failed. Retry {RetryCount} after {Delay}ms",
                        args.AttemptNumber,
                        args.RetryDelay.TotalMilliseconds);
                    return ValueTask.CompletedTask;
                }
            })
            .Build();
    }

    /// <summary>
    /// Circuit breaker for RabbitMQ operations
    /// Opens after 10 consecutive failures, stays open for 60 seconds
    /// </summary>
    public static ResiliencePipeline CreateRabbitMqCircuitBreakerPolicy(ILogger logger)
    {
        return new ResiliencePipelineBuilder()
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(IsTransientMessagingError),
                FailureRatio = 1.0,
                MinimumThroughput = 10,
                BreakDuration = TimeSpan.FromSeconds(60),
                OnOpened = args =>
                {
                    logger.LogError(
                        args.Outcome.Exception,
                        "RabbitMQ circuit breaker opened for {Duration}s",
                        args.BreakDuration.TotalSeconds);
                    return ValueTask.CompletedTask;
                },
                OnClosed = args =>
                {
                    logger.LogInformation("RabbitMQ circuit breaker reset");
                    return ValueTask.CompletedTask;
                },
                OnHalfOpened = args =>
                {
                    logger.LogInformation("RabbitMQ circuit breaker half-open, testing...");
                    return ValueTask.CompletedTask;
                }
            })
            .Build();
    }

    /// <summary>
    /// Timeout policy for operations
    /// </summary>
    public static ResiliencePipeline CreateTimeoutPolicy(TimeSpan timeout)
    {
        return new ResiliencePipelineBuilder()
            .AddTimeout(new TimeoutStrategyOptions
            {
                Timeout = timeout
            })
            .Build();
    }

    /// <summary>
    /// Combined policy: Retry -> Circuit Breaker -> Timeout
    /// Recommended for critical operations
    /// </summary>
    public static ResiliencePipeline CreateDatabaseResiliencePolicy(ILogger logger)
    {
        return new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(IsTransientDatabaseError),
                MaxRetryAttempts = 3,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromMilliseconds(100),
                OnRetry = args =>
                {
                    logger.LogWarning(
                        args.Outcome.Exception,
                        "Database operation failed. Retry {RetryCount} after {Delay}ms",
                        args.AttemptNumber,
                        args.RetryDelay.TotalMilliseconds);
                    return ValueTask.CompletedTask;
                }
            })
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(IsTransientDatabaseError),
                FailureRatio = 1.0,
                MinimumThroughput = 5,
                BreakDuration = TimeSpan.FromSeconds(30)
            })
            .AddTimeout(new TimeoutStrategyOptions
            {
                Timeout = TimeSpan.FromSeconds(10)
            })
            .Build();
    }

    /// <summary>
    /// Combined policy for messaging operations
    /// </summary>
    public static ResiliencePipeline CreateMessagingResiliencePolicy(ILogger logger)
    {
        return new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(IsTransientMessagingError),
                MaxRetryAttempts = 5,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromMilliseconds(200),
                UseJitter = true
            })
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(IsTransientMessagingError),
                FailureRatio = 1.0,
                MinimumThroughput = 10,
                BreakDuration = TimeSpan.FromSeconds(60)
            })
            .AddTimeout(new TimeoutStrategyOptions
            {
                Timeout = TimeSpan.FromSeconds(5)
            })
            .Build();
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
