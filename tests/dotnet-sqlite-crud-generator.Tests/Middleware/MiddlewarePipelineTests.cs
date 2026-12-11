#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.ComponentModel.DataAnnotations;
using DotNet.SQLite.CrudGenerator.Middleware;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests.Middleware;

/// <summary>
/// Contains tests for <see cref="MiddlewarePipeline"/> and the built-in middleware it composes,
/// exercising only their public APIs.
/// </summary>
public sealed class MiddlewarePipelineTests
{
    private sealed record TestRequest(string ClientId) : IClientIdentified
    {
        public string GetClientId() => ClientId;
    }

    private sealed record ValidatedRequest([property: Required] string? Name);

    /// <summary>
    /// A step that logs entry and exit and forwards to the next step.
    /// </summary>
    private sealed class RecordingStep(string name, List<string> log) : IPipelineStep
    {
        public async Task<PipelineStepResult> ExecuteAsync<TRequest, TResponse>(
            TRequest request,
            PipelineStepDelegate<TRequest, TResponse> next)
            where TRequest : class
            where TResponse : class
        {
            log.Add($"before:{name}");
            var result = await next(request);
            log.Add($"after:{name}");
            return result;
        }
    }

    /// <summary>
    /// A step that returns a result without calling the next step.
    /// </summary>
    private sealed class ShortCircuitStep : IPipelineStep
    {
        public Task<PipelineStepResult> ExecuteAsync<TRequest, TResponse>(
            TRequest request,
            PipelineStepDelegate<TRequest, TResponse> next)
            where TRequest : class
            where TResponse : class
        {
            return Task.FromResult(new PipelineStepResult
            {
                Success = true,
                Message = "served by short-circuit step"
            });
        }
    }

    private static MiddlewarePipeline CreatePipeline(params IPipelineStep[] steps) =>
        new(steps, new ServiceCollection().BuildServiceProvider());

    private static object? GetDataValue(PipelineStepResult result, string name) =>
        result.Data!.GetType().GetProperty(name)!.GetValue(result.Data);

    /// <summary>
    /// Verifies that steps run in registration order on the way in and unwind in reverse on the way out.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_StepsRegisteredInOrder_RunInOrderAndUnwindInReverse()
    {
        // Arrange
        var log = new List<string>();
        var pipeline = CreatePipeline(
            new RecordingStep("A", log),
            new RecordingStep("B", log),
            new RecordingStep("C", log));

        // Act
        var result = await pipeline.ExecuteAsync<TestRequest, string>(new TestRequest("client"));

        // Assert
        result.Success.Should().BeTrue();
        log.Should().Equal("before:A", "before:B", "before:C", "after:C", "after:B", "after:A");
    }

    /// <summary>
    /// Verifies that a step which does not call next returns its own result and prevents later steps from running.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_StepDoesNotCallNext_ShortCircuitsLaterSteps()
    {
        // Arrange
        var log = new List<string>();
        var pipeline = CreatePipeline(
            new ShortCircuitStep(),
            new RecordingStep("later", log));

        // Act
        var result = await pipeline.ExecuteAsync<TestRequest, string>(new TestRequest("client"));

        // Assert
        result.Message.Should().Be("served by short-circuit step");
        log.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that an exception thrown by a downstream step is returned as a failed result by
    /// <see cref="ErrorHandlingMiddleware"/> rather than propagating to the caller.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_DownstreamStepThrows_ErrorHandlingReturnsFailedResult()
    {
        // Arrange
        var middleware = new ErrorHandlingMiddleware();
        var request = new TestRequest("client");

        // Act
        var result = await middleware.ExecuteAsync<TestRequest, string>(
            request,
            _ => throw new InvalidOperationException("downstream failure"));

        // Assert
        result.Success.Should().BeFalse();
        result.Message.Should().Be("An unexpected error occurred");
        GetDataValue(result, "code").Should().Be("INTERNAL_ERROR");
    }

    /// <summary>
    /// Verifies that <see cref="ValidationMiddleware"/> rejects an invalid request and the handler step never runs.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_InvalidRequest_RejectedBeforeHandlerRuns()
    {
        // Arrange
        var log = new List<string>();
        var pipeline = CreatePipeline(
            new ValidationMiddleware(),
            new RecordingStep("handler", log));

        // Act
        var result = await pipeline.ExecuteAsync<ValidatedRequest, string>(new ValidatedRequest(Name: null));

        // Assert
        result.Success.Should().BeFalse();
        GetDataValue(result, "code").Should().Be("VALIDATION_FAILED");
        log.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that with a limit of two, the third request from the same client is rejected
    /// while a request from a different client is still admitted.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ThirdRequestSameClient_RejectedWhileOtherClientAllowed()
    {
        // Arrange
        var pipeline = CreatePipeline(new RateLimitingMiddleware(requestsPerWindow: 2, windowSeconds: 60));
        var clientA = new TestRequest("client-a");
        var clientB = new TestRequest("client-b");

        // Act
        var firstA = await pipeline.ExecuteAsync<TestRequest, string>(clientA);
        var secondA = await pipeline.ExecuteAsync<TestRequest, string>(clientA);
        var thirdA = await pipeline.ExecuteAsync<TestRequest, string>(clientA);
        var firstB = await pipeline.ExecuteAsync<TestRequest, string>(clientB);

        // Assert
        firstA.Success.Should().BeTrue();
        secondA.Success.Should().BeTrue();
        thirdA.Success.Should().BeFalse();
        GetDataValue(thirdA, "code").Should().Be("RATE_LIMIT_EXCEEDED");
        firstB.Success.Should().BeTrue();
    }

    /// <summary>
    /// Verifies that <see cref="RateLimitingMiddleware.ResetLimits"/> clears the recorded requests so a
    /// previously rejected client is admitted again.
    /// </summary>
    [Fact]
    public async Task ResetLimits_AfterRejection_RestoresAccess()
    {
        // Arrange
        var rateLimiter = new RateLimitingMiddleware(requestsPerWindow: 2, windowSeconds: 60);
        var pipeline = CreatePipeline(rateLimiter);
        var client = new TestRequest("client");

        await pipeline.ExecuteAsync<TestRequest, string>(client);
        await pipeline.ExecuteAsync<TestRequest, string>(client);
        var rejected = await pipeline.ExecuteAsync<TestRequest, string>(client);
        rejected.Success.Should().BeFalse();

        // Act
        rateLimiter.ResetLimits();
        var afterReset = await pipeline.ExecuteAsync<TestRequest, string>(client);

        // Assert
        afterReset.Success.Should().BeTrue();
    }
}
