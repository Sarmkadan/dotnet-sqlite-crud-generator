#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DotNet.SQLite.CrudGenerator.Integration;

/// <summary>
/// Webhook handler for sending event notifications to external endpoints.
/// Supports payload signing, retry logic, and delivery tracking.
/// </summary>
public sealed class WebhookHandler
{
    private const int DefaultMaxHistorySize = 1000;
    private const int MaxResponseContentBytes = 4096;

    private readonly HttpRequestExecutor _httpExecutor;
    private readonly ConcurrentDictionary<string, WebhookEndpoint> _endpoints = new();
    private readonly Queue<DeliveryAttempt> _deliveryHistory = new();
    private readonly object _historyLock = new();
    private readonly int _maxHistorySize;
    private readonly string _signingSecret;

    /// <summary>
    /// Initializes a new handler that signs every payload with <paramref name="signingSecret"/>.
    /// </summary>
    /// <param name="httpClient">The client used to deliver webhooks.</param>
    /// <param name="signingSecret">The shared HMAC-SHA256 secret receivers use with <see cref="VerifySignature"/>. Must not be null, empty or whitespace.</param>
    /// <param name="maxHistorySize">The maximum number of delivery attempts kept in memory. When exceeded, the oldest attempts are evicted. Must be greater than zero.</param>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="httpClient"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown if <paramref name="signingSecret"/> is null, empty or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if <paramref name="maxHistorySize"/> is less than or equal to zero.</exception>
    public WebhookHandler(HttpClient httpClient, string signingSecret, int maxHistorySize = DefaultMaxHistorySize)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(signingSecret);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxHistorySize);

        _httpExecutor = new HttpRequestExecutor(httpClient, maxRetries: 3, retryDelayMs: 5000);
        _signingSecret = signingSecret;
        _maxHistorySize = maxHistorySize;
    }

    public void RegisterEndpoint(string name, Uri url, string[] eventTypes, bool active = true)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(eventTypes);

        var endpoint = new WebhookEndpoint
        {
            Name = name,
            Url = url,
            EventTypes = eventTypes,
            Active = active,
            CreatedAt = DateTime.UtcNow
        };

        _endpoints[name] = endpoint;
    }

    public Task<bool> SendWebhookAsync<T>(string eventType, T payload)
        => SendWebhookAsync(eventType, payload, CancellationToken.None);

    /// <summary>
    /// Delivers the payload to all active endpoints subscribed to <paramref name="eventType"/> in parallel.
    /// </summary>
    /// <typeparam name="T">The payload type, serialized with <see cref="JsonSerializer"/>.</typeparam>
    /// <param name="eventType">The event type to deliver.</param>
    /// <param name="payload">The payload to serialize and send.</param>
    /// <param name="cancellationToken">Cancels in-flight requests and pending retry delays. Cancelled deliveries are not recorded in the history.</param>
    /// <returns>True if at least one endpoint was targeted and every delivery succeeded; false otherwise.</returns>
    /// <exception cref="OperationCanceledException">Thrown if <paramref name="cancellationToken"/> is cancelled.</exception>
    public async Task<bool> SendWebhookAsync<T>(string eventType, T payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eventType);

        var activeEndpoints = _endpoints.Values
            .Where(e => e.Active && e.EventTypes.Contains(eventType))
            .ToList();

        if (!activeEndpoints.Any())
            return false;

        var json = JsonSerializer.Serialize(payload);

        var results = await Task.WhenAll(activeEndpoints.Select(endpoint =>
            DeliverAsync(endpoint, eventType, json, cancellationToken)));

        return results.All(delivered => delivered);
    }

    public void DisableEndpoint(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (_endpoints.TryGetValue(name, out var endpoint))
            endpoint.Active = false;
    }

    public void EnableEndpoint(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (_endpoints.TryGetValue(name, out var endpoint))
            endpoint.Active = true;
    }

    public IEnumerable<WebhookEndpoint> GetEndpoints()
    {
        return _endpoints.Values.ToList();
    }

    public IEnumerable<DeliveryAttempt> GetDeliveryHistory(string? webhookName = null)
    {
        IEnumerable<DeliveryAttempt> history = SnapshotHistory();

        if (!string.IsNullOrEmpty(webhookName))
            history = history.Where(h => h.WebhookName == webhookName);

        return history.OrderByDescending(h => h.AttemptedAt).Take(100);
    }

    public WebhookStatistics GetStatistics()
    {
        var deliveries = SnapshotHistory();

        return new WebhookStatistics
        {
            RegisteredEndpoints = _endpoints.Count,
            ActiveEndpoints = _endpoints.Values.Count(e => e.Active),
            TotalDeliveries = deliveries.Length,
            SuccessfulDeliveries = deliveries.Count(d => d.Success),
            FailedDeliveries = deliveries.Count(d => !d.Success)
        };
    }

    /// <summary>
    /// Verifies an <c>X-Webhook-Signature</c> header against the raw payload that was received.
    /// </summary>
    /// <param name="payload">The request body exactly as received, before any deserialization or re-serialization.</param>
    /// <param name="signatureHeader">The header value in the form <c>sha256=</c> followed by lowercase hex. Null or empty returns false.</param>
    /// <param name="secret">The signing secret shared with the sender.</param>
    /// <returns>True if the header is the HMAC-SHA256 of the payload under the secret; otherwise, false.</returns>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="payload"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown if <paramref name="secret"/> is null, empty or whitespace.</exception>
    public static bool VerifySignature(string payload, string? signatureHeader, string secret)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);

        if (string.IsNullOrEmpty(signatureHeader))
            return false;

        var expected = Encoding.UTF8.GetBytes(ComputeSignature(payload, secret));
        var provided = Encoding.UTF8.GetBytes(signatureHeader);

        return CryptographicOperations.FixedTimeEquals(expected, provided);
    }

    private async Task<bool> DeliverAsync(WebhookEndpoint endpoint, string eventType, string json, CancellationToken cancellationToken)
    {
        var attempt = new DeliveryAttempt
        {
            WebhookName = endpoint.Name,
            EventType = eventType,
            AttemptedAt = DateTime.UtcNow,
            DeliveryId = Guid.NewGuid()
        };

        try
        {
            using var content = new StringContent(json, Encoding.UTF8, "application/json");

            // Add signature header
            var signature = ComputeSignature(json, _signingSecret);
            content.Headers.Add("X-Webhook-Signature", signature);
            content.Headers.Add("X-Webhook-Event", eventType);
            content.Headers.Add("X-Delivery-ID", attempt.DeliveryId.ToString());

            using var response = await _httpExecutor.PostAsync(endpoint.Url.ToString(), content, cancellationToken);

            attempt.Success = response.IsSuccessStatusCode;
            attempt.StatusCode = (int)response.StatusCode;
            attempt.ResponseContent = await ReadResponseContentAsync(response.Content, cancellationToken);

            endpoint.LastDeliveryAt = DateTime.UtcNow;
            endpoint.RecordDelivery();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            attempt.Success = false;
            attempt.Error = ex.Message;
            endpoint.RecordFailure();
        }

        AddToHistory(attempt);
        return attempt.Success;
    }

    private void AddToHistory(DeliveryAttempt attempt)
    {
        lock (_historyLock)
        {
            _deliveryHistory.Enqueue(attempt);

            while (_deliveryHistory.Count > _maxHistorySize)
                _deliveryHistory.Dequeue();
        }
    }

    private DeliveryAttempt[] SnapshotHistory()
    {
        lock (_historyLock)
        {
            return _deliveryHistory.ToArray();
        }
    }

    private static async Task<string> ReadResponseContentAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);

        var buffer = new byte[MaxResponseContentBytes];
        var total = 0;

        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken);
            if (read == 0)
                break;

            total += read;
        }

        return Encoding.UTF8.GetString(buffer, 0, total);
    }

    private static string ComputeSignature(string payload, string secret)
    {
        using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret)))
        {
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
            return "sha256=" + BitConverter.ToString(hash).Replace("-", "").ToLower();
        }
    }
}

public sealed class WebhookEndpoint
{
    private int _deliveryCount;
    private int _failureCount;

    public string Name { get; set; } = string.Empty;
    public Uri Url { get; set; } = null!;
    public string[] EventTypes { get; set; } = [];
    public bool Active { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastDeliveryAt { get; set; }

    public int DeliveryCount
    {
        get => Volatile.Read(ref _deliveryCount);
        set => Volatile.Write(ref _deliveryCount, value);
    }

    public int FailureCount
    {
        get => Volatile.Read(ref _failureCount);
        set => Volatile.Write(ref _failureCount, value);
    }

    internal void RecordDelivery() => Interlocked.Increment(ref _deliveryCount);

    internal void RecordFailure() => Interlocked.Increment(ref _failureCount);
}

public sealed class DeliveryAttempt
{
    public Guid DeliveryId { get; set; }
    public string WebhookName { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public DateTime AttemptedAt { get; set; }
    public bool Success { get; set; }
    public int StatusCode { get; set; }

    /// <summary>
    /// The first 4096 bytes of the response body decoded as UTF-8. Longer bodies are cut at that byte count,
    /// which may split a multi-byte character. Empty when the response has no body.
    /// </summary>
    public string? ResponseContent { get; set; }

    public string? Error { get; set; }
}

public sealed class WebhookStatistics
{
    public int RegisteredEndpoints { get; set; }
    public int ActiveEndpoints { get; set; }
    public int TotalDeliveries { get; set; }
    public int SuccessfulDeliveries { get; set; }
    public int FailedDeliveries { get; set; }
}
