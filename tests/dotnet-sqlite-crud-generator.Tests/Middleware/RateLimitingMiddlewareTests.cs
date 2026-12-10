#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// ====================================================================

using DotNet.SQLite.CrudGenerator.Middleware;
using FluentAssertions;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests.Middleware;

/// <summary>
/// Contains unit tests for <see cref="RateLimitingMiddleware"/> and <see cref="RateLimitBucket"/>,
/// verifying that the limit holds under concurrent access and that retry-after values are rounded up.
/// </summary>
public sealed class RateLimitingMiddlewareTests
{
    private sealed record TestRequest(string ClientId) : IClientIdentified
    {
        public string GetClientId() => ClientId;
    }

    private static readonly PipelineStepDelegate<TestRequest, string> Next =
        _ => Task.FromResult(new PipelineStepResult { Success = true });

    /// <summary>
    /// Verifies that 200 concurrent calls from the same client admit exactly the configured number of requests.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_200ParallelRequestsSameClient_AdmitsExactlyLimit()
    {
        // Arrange
        var middleware = new RateLimitingMiddleware(requestsPerWindow: 50, windowSeconds: 60);
        var request = new TestRequest("parallel-client");
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, 200)
            .Select(_ => Task.Run(async () =>
            {
                await start.Task;
                return await middleware.ExecuteAsync<TestRequest, string>(request, Next);
            }))
            .ToArray();

        // Act
        start.SetResult();
        var results = await Task.WhenAll(tasks);

        // Assert
        results.Count(r => r.Success).Should().Be(50);
        results.Count(r => !r.Success).Should().Be(150);
    }

    /// <summary>
    /// Verifies that a rejected request whose window is nearly expired reports a retry-after of at least one second.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_RejectedNearlyExpiredWindow_ReturnsRetryAfterAtLeastOneSecond()
    {
        // Arrange
        var middleware = new RateLimitingMiddleware(requestsPerWindow: 1, windowSeconds: 2);
        var request = new TestRequest("retry-client");
        var admitted = await middleware.ExecuteAsync<TestRequest, string>(request, Next);
        admitted.Success.Should().BeTrue();

        // Wait until less than one second of the 2-second window remains.
        await Task.Delay(TimeSpan.FromMilliseconds(1500));

        // Act
        var rejected = await middleware.ExecuteAsync<TestRequest, string>(request, Next);

        // Assert
        rejected.Success.Should().BeFalse();
        var retryAfter = (int)rejected.Data!.GetType().GetProperty("retryAfterSeconds")!.GetValue(rejected.Data)!;
        retryAfter.Should().BeGreaterThanOrEqualTo(1);
    }

    /// <summary>
    /// Verifies that <see cref="RateLimitBucket.TryAcquire(out TimeSpan)"/> admits requests up to the limit and rejects the next one.
    /// </summary>
    [Fact]
    public void TryAcquire_AtLimit_RejectsWithPositiveRetryAfter()
    {
        // Arrange
        var bucket = new RateLimitBucket(maxRequests: 2, timeWindow: TimeSpan.FromMinutes(1));

        // Act
        var first = bucket.TryAcquire(out _);
        var second = bucket.TryAcquire(out _);
        var third = bucket.TryAcquire(out var retryAfter);

        // Assert
        first.Should().BeTrue();
        second.Should().BeTrue();
        third.Should().BeFalse();
        retryAfter.Should().BeGreaterThan(TimeSpan.Zero);
        bucket.RequestCount.Should().Be(2);
    }
}
