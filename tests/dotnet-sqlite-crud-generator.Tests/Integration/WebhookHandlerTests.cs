#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Net;
using DotNet.SQLite.CrudGenerator.Integration;
using FluentAssertions;
using Xunit;

namespace DotNet.SQLite.CrudGenerator.Tests.Integration;

/// <summary>
/// Contains tests for <see cref="WebhookHandler"/> using an in-process stub <see cref="HttpMessageHandler"/>,
/// so no network traffic is generated.
/// </summary>
public sealed class WebhookHandlerTests
{
    private const string Secret = "test-signing-secret";
    private const string EventType = "order.created";
    private const string Endpoint = "orders";

    private static readonly Uri _endpointUrl = new("https://webhooks.test/orders");

    private readonly TaskCompletionSource _bothInFlight = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _inFlight;

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> Ok(string body = "")
        => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });

    private static WebhookHandler CreateHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond,
        int? maxHistorySize = null)
    {
        var client = new HttpClient(new StubHttpMessageHandler(respond));
        var handler = maxHistorySize is int size
            ? new WebhookHandler(client, Secret, size)
            : new WebhookHandler(client, Secret);

        handler.RegisterEndpoint(Endpoint, _endpointUrl, [EventType]);
        return handler;
    }

    private static Guid DeliveryIdOf(HttpRequestMessage request)
        => Guid.Parse(request.Content!.Headers.GetValues("X-Delivery-ID").Single());

    [Fact]
    public async Task SendWebhookAsync_MoreDeliveriesThanCapacity_EvictsOldestFirst()
    {
        // Arrange
        var deliveryIds = new List<Guid>();
        var handler = CreateHandler((request, _) =>
        {
            deliveryIds.Add(DeliveryIdOf(request));
            return Ok();
        }, maxHistorySize: 3);

        // Act
        for (var i = 0; i < 5; i++)
        {
            await handler.SendWebhookAsync(EventType, new { Index = i });
        }

        // Assert
        var history = handler.GetDeliveryHistory().Select(a => a.DeliveryId).ToList();
        history.Should().HaveCount(3);
        history.Should().BeEquivalentTo(deliveryIds.TakeLast(3));
        handler.GetStatistics().TotalDeliveries.Should().Be(3);
    }

    [Fact]
    public async Task SendWebhookAsync_DefaultCapacity_KeepsLatestThousandAttempts()
    {
        // Arrange
        var deliveryIds = new List<Guid>();
        var handler = CreateHandler((request, _) =>
        {
            deliveryIds.Add(DeliveryIdOf(request));
            return Ok();
        });

        // Act
        for (var i = 0; i < 1005; i++)
        {
            await handler.SendWebhookAsync(EventType, new { Index = i });
        }

        // Assert
        handler.GetStatistics().TotalDeliveries.Should().Be(1000);
        handler.GetDeliveryHistory().Select(a => a.DeliveryId)
            .Should().BeSubsetOf(deliveryIds.TakeLast(1000));
    }

    [Fact]
    public void Constructor_NonPositiveHistorySize_ThrowsArgumentOutOfRange()
    {
        // Arrange
        var client = new HttpClient(new StubHttpMessageHandler((_, _) => Ok()));

        // Act
        var act = () => new WebhookHandler(client, Secret, 0);

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Constructor_MissingSigningSecret_Throws(string? secret)
    {
        // Arrange
        var client = new HttpClient(new StubHttpMessageHandler((_, _) => Ok()));

        // Act
        var act = () => new WebhookHandler(client, secret!);

        // Assert
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task SendWebhookAsync_CancelledDuringRequest_ThrowsAndRecordsNothing()
    {
        // Arrange
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var handler = CreateHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        // Act
        Func<Task<bool>> act = () => handler.SendWebhookAsync(EventType, new { Id = 1 }, cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        handler.GetDeliveryHistory().Should().BeEmpty();
        handler.GetEndpoints().Single().FailureCount.Should().Be(0);
    }

    [Fact]
    public async Task SendWebhookAsync_AlreadyCancelled_ThrowsOperationCanceled()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var handler = CreateHandler((_, _) => Ok());

        // Act
        Func<Task<bool>> act = () => handler.SendWebhookAsync(EventType, new { Id = 1 }, cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        handler.GetDeliveryHistory().Should().BeEmpty();
    }

    [Fact]
    public async Task SendWebhookAsync_MultipleEndpoints_DeliversInParallel()
    {
        // Arrange: each request waits until both are in flight. Sequential delivery would time out.
        var client = new HttpClient(new StubHttpMessageHandler(async (_, ct) =>
        {
            if (Interlocked.Increment(ref _inFlight) == 2)
                _bothInFlight.SetResult();

            await _bothInFlight.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        var handler = new WebhookHandler(client, Secret);
        handler.RegisterEndpoint("first", new Uri("https://a.test/hook"), [EventType]);
        handler.RegisterEndpoint("second", new Uri("https://b.test/hook"), [EventType]);

        // Act
        var delivered = await handler.SendWebhookAsync(EventType, new { Id = 1 });

        // Assert
        delivered.Should().BeTrue();
        handler.GetDeliveryHistory().Should().HaveCount(2).And.OnlyContain(a => a.Success);
    }

    [Fact]
    public async Task SendWebhookAsync_ConcurrentSends_CountsEveryDelivery()
    {
        // Arrange
        var handler = CreateHandler((_, _) => Ok());

        // Act
        await Task.WhenAll(Enumerable.Range(0, 50).Select(i =>
            handler.SendWebhookAsync(EventType, new { Index = i })));

        // Assert
        var endpoint = handler.GetEndpoints().Single();
        endpoint.DeliveryCount.Should().Be(50);
        endpoint.FailureCount.Should().Be(0);
    }

    [Fact]
    public async Task SendWebhookAsync_LargeResponseBody_TruncatesResponseContent()
    {
        // Arrange
        var handler = CreateHandler((_, _) => Ok(new string('x', 10_000)));

        // Act
        await handler.SendWebhookAsync(EventType, new { Id = 1 });

        // Assert
        handler.GetDeliveryHistory().Single().ResponseContent.Should().HaveLength(4096);
    }

    [Fact]
    public async Task SendWebhookAsync_SignedPayload_VerifiesWithSharedSecret()
    {
        // Arrange
        string? body = null;
        string? signature = null;
        var handler = CreateHandler(async (request, ct) =>
        {
            body = await request.Content!.ReadAsStringAsync(ct);
            signature = request.Content.Headers.GetValues("X-Webhook-Signature").Single();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        // Act
        await handler.SendWebhookAsync(EventType, new { Id = 42 });

        // Assert
        signature.Should().StartWith("sha256=");
        WebhookHandler.VerifySignature(body!, signature, Secret).Should().BeTrue();
        WebhookHandler.VerifySignature(body! + " ", signature, Secret).Should().BeFalse();
        WebhookHandler.VerifySignature(body!, signature, "other-secret").Should().BeFalse();
        WebhookHandler.VerifySignature(body!, null, Secret).Should().BeFalse();
        WebhookHandler.VerifySignature(body!, "sha256=00", Secret).Should().BeFalse();
    }
}
