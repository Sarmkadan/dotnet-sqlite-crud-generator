#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// ====================================================================

using System.Collections.Concurrent;

namespace DotNet.SQLite.CrudGenerator.Middleware;

/// <summary>
/// Middleware for implementing rate limiting based on client identity.
/// Uses a sliding window algorithm to track request counts per client.
/// Prevents abuse by limiting requests to a configured threshold per time window.
/// </summary>
public sealed class RateLimitingMiddleware : IPipelineStep
{
    private readonly int _requestsPerWindow;
    private readonly TimeSpan _timeWindow;
    private readonly ConcurrentDictionary<string, RateLimitBucket> _buckets = new();

    public RateLimitingMiddleware(int requestsPerWindow = 100, int windowSeconds = 60)
    {
        _requestsPerWindow = requestsPerWindow;
        _timeWindow = TimeSpan.FromSeconds(windowSeconds);
    }

    /// <summary>
    /// Creates a new instance of <see cref="RateLimitingMiddleware"/> with default configuration.
    /// </summary>
    /// <returns>A new <see cref="RateLimitingMiddleware"/> instance.</returns>
    public static RateLimitingMiddleware Create() => new();

    public async Task<PipelineStepResult> ExecuteAsync<TRequest, TResponse>(TRequest request, PipelineStepDelegate<TRequest, TResponse> next)
        where TRequest : class
        where TResponse : class
    {
        var clientId = GetClientIdentity(request);
        var bucket = GetOrCreateBucket(clientId);

        if (!bucket.TryAcquire(out var retryAfter))
        {
            return new PipelineStepResult
            {
                Success = false,
                Message = "Rate limit exceeded",
                Data = new
                {
                    error = "Too many requests",
                    code = "RATE_LIMIT_EXCEEDED",
                    retryAfterSeconds = (int)Math.Ceiling(retryAfter.TotalSeconds)
                }
            };
        }

        return await next(request);
    }

    private string GetClientIdentity<T>(T request) where T : class
    {
        if (request is IClientIdentified identified)
            return identified.GetClientId();

        // Fallback to request type as default client
        return request.GetType().Name;
    }

    private RateLimitBucket GetOrCreateBucket(string clientId)
    {
        return _buckets.AddOrUpdate(
            clientId,
            _ => new RateLimitBucket(_requestsPerWindow, _timeWindow),
            (_, existing) => existing);
    }

    public void ResetLimits()
    {
        _buckets.Clear();
    }

    public RateLimitStatistics GetStatistics()
    {
        return new RateLimitStatistics
        {
            TotalClients = _buckets.Count,
            ClientLimits = _buckets.ToDictionary(
                kvp => kvp.Key,
                kvp => new ClientRateLimitInfo
                {
                    RequestCount = kvp.Value.RequestCount,
                    ResetTime = kvp.Value.ResetTime,
                    IsAllowed = kvp.Value.IsAllowed()
                })
        };
    }
}

public interface IClientIdentified
{
    string GetClientId();
}

public sealed class RateLimitBucket
{
    private readonly int _maxRequests;
    private readonly TimeSpan _timeWindow;
    private readonly Lock _gate = new();
    private readonly Queue<DateTime> _requestTimes = new();
    private DateTime _resetTime;

    /// <summary>
    /// Gets the UTC time at which the window resets, i.e. the last recorded request plus the time window.
    /// </summary>
    public DateTime ResetTime
    {
        get
        {
            lock (_gate)
                return _resetTime;
        }
    }

    /// <summary>
    /// Gets the number of requests recorded within the current time window.
    /// </summary>
    public int RequestCount
    {
        get
        {
            lock (_gate)
                return _requestTimes.Count;
        }
    }

    public RateLimitBucket(int maxRequests, TimeSpan timeWindow)
    {
        _maxRequests = maxRequests;
        _timeWindow = timeWindow;
        _resetTime = DateTime.UtcNow.Add(timeWindow);
    }

    /// <summary>
    /// Atomically checks the limit and, if a slot is free, records the request.
    /// </summary>
    /// <param name="retryAfter">
    /// When the request is rejected, the time until the oldest request leaves the window; otherwise <see cref="TimeSpan.Zero"/>.
    /// </param>
    /// <returns><c>true</c> if the request was admitted and recorded; otherwise <c>false</c>.</returns>
    public bool TryAcquire(out TimeSpan retryAfter)
    {
        lock (_gate)
        {
            CleanupExpiredRequests();
            if (_requestTimes.Count < _maxRequests)
            {
                RecordRequestLocked();
                retryAfter = TimeSpan.Zero;
                return true;
            }

            retryAfter = GetRetryAfterLocked();
            return false;
        }
    }

    /// <summary>
    /// Atomically checks the limit and, if a slot is free, records the request.
    /// </summary>
    /// <returns><c>true</c> if the request was admitted and recorded; otherwise <c>false</c>.</returns>
    public bool TryAcquire() => TryAcquire(out _);

    /// <summary>
    /// Checks whether a request would currently be admitted. Does not record a request;
    /// use <see cref="TryAcquire()"/> to check and record in one step.
    /// </summary>
    public bool IsAllowed()
    {
        lock (_gate)
        {
            CleanupExpiredRequests();
            return _requestTimes.Count < _maxRequests;
        }
    }

    /// <summary>
    /// Records a request unconditionally, without checking the limit.
    /// Prefer <see cref="TryAcquire()"/>, which enforces the limit atomically.
    /// </summary>
    public void RecordRequest()
    {
        lock (_gate)
        {
            CleanupExpiredRequests();
            RecordRequestLocked();
        }
    }

    /// <summary>
    /// Gets the time until the oldest recorded request leaves the window.
    /// </summary>
    /// <returns>A non-negative <see cref="TimeSpan"/>; zero when no requests are recorded or the window has already elapsed.</returns>
    public TimeSpan GetRetryAfter()
    {
        lock (_gate)
        {
            CleanupExpiredRequests();
            return GetRetryAfterLocked();
        }
    }

    private void RecordRequestLocked()
    {
        var now = DateTime.UtcNow;
        _requestTimes.Enqueue(now);
        _resetTime = now.Add(_timeWindow);
    }

    private TimeSpan GetRetryAfterLocked()
    {
        if (_requestTimes.Count == 0)
            return TimeSpan.Zero;

        var oldestRequest = _requestTimes.Peek();
        var retryAfter = oldestRequest.Add(_timeWindow) - DateTime.UtcNow;
        return retryAfter > TimeSpan.Zero ? retryAfter : TimeSpan.Zero;
    }

    private void CleanupExpiredRequests()
    {
        var cutoff = DateTime.UtcNow.Subtract(_timeWindow);
        while (_requestTimes.Count > 0 && _requestTimes.Peek() < cutoff)
            _requestTimes.Dequeue();
    }
}

public sealed class RateLimitStatistics
{
    public int TotalClients { get; set; }
    public Dictionary<string, ClientRateLimitInfo> ClientLimits { get; set; } = new();
}

public sealed class ClientRateLimitInfo
{
    public int RequestCount { get; set; }
    public DateTime ResetTime { get; set; }
    public bool IsAllowed { get; set; }
}
