using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Workers;

/// <summary>
/// Durable historian store-and-forward transport. Durability is owned by SensorData
/// plus the persisted sync cursor; this transport only acknowledges a batch when the
/// remote endpoint explicitly echoes the last durable row id.
/// </summary>
public sealed class HttpStoreAndForwardTarget : ISyncTarget
{
    public const string AckLastIdHeader = "X-EdgeGateway-Ack-Last-Id";
    public const string BatchIdHeader = "X-EdgeGateway-Batch-Id";
    public const string FirstIdHeader = "X-EdgeGateway-First-Id";
    public const string LastIdHeader = "X-EdgeGateway-Last-Id";

    private readonly HttpClient _client;
    private readonly Uri _endpoint;
    private readonly string? _bearerToken;
    private readonly int _maxAttempts;

    public HttpStoreAndForwardTarget(HttpClient client, Uri endpoint, string? bearerToken = null, int maxAttempts = 3)
    {
        if (endpoint.Scheme is not ("http" or "https"))
            throw new ArgumentException("Sync endpoint must use HTTP or HTTPS.", nameof(endpoint));
        if (maxAttempts < 1 || maxAttempts > 10)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        _client = client;
        _endpoint = endpoint;
        _bearerToken = string.IsNullOrWhiteSpace(bearerToken) ? null : bearerToken.Trim();
        _maxAttempts = maxAttempts;
    }

    public async Task<SyncResult> PushAsync(IReadOnlyList<SensorRecord> records, CancellationToken cancellationToken = default)
    {
        if (records.Count == 0) return SyncResult.Ok();
        if (records.Any(x => x.Id is null))
            return SyncResult.Fail("Store-and-forward requires durable historian row IDs.");

        var firstId = records[0].Id!.Value;
        var lastId = records[^1].Id!.Value;
        if (records.Zip(records.Skip(1), (a, b) => a.Id!.Value < b.Id!.Value).Any(inOrder => !inOrder))
            return SyncResult.Fail("Store-and-forward batch must be strictly ordered by historian ID.");

        var batchId = $"sensor-{firstId}-{lastId}-{records.Count}";
        var payload = BuildPayload(records, batchId);
        string? lastError = null;

        for (var attempt = 1; attempt <= _maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
                {
                    Content = new ByteArrayContent(payload),
                };
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                request.Headers.TryAddWithoutValidation(BatchIdHeader, batchId);
                request.Headers.TryAddWithoutValidation(FirstIdHeader, firstId.ToString(CultureInfo.InvariantCulture));
                request.Headers.TryAddWithoutValidation(LastIdHeader, lastId.ToString(CultureInfo.InvariantCulture));
                if (_bearerToken is not null)
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _bearerToken);

                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    if (!response.Headers.TryGetValues(AckLastIdHeader, out var values)
                        || !long.TryParse(values.SingleOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ackId)
                        || ackId != lastId)
                    {
                        return SyncResult.Fail(
                            $"Remote target returned success without matching {AckLastIdHeader}={lastId}; batch remains pending.");
                    }
                    return SyncResult.Ok();
                }

                lastError = $"Remote sync target returned HTTP {(int)response.StatusCode} ({response.StatusCode}).";
                if (!IsTransient(response.StatusCode)) return SyncResult.Fail(lastError);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (HttpRequestException ex)
            {
                lastError = ex.Message;
            }
            catch (TaskCanceledException ex)
            {
                lastError = ex.Message;
            }

            if (attempt < _maxAttempts)
                await Task.Delay(TimeSpan.FromMilliseconds(100 * Math.Pow(2, attempt - 1)), cancellationToken);
        }

        return SyncResult.Fail(lastError ?? "Remote sync target did not acknowledge the batch.");
    }

    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
        || (int)status >= 500;

    private static byte[] BuildPayload(IReadOnlyList<SensorRecord> records, string batchId)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("batchId", batchId);
            writer.WriteNumber("firstId", records[0].Id!.Value);
            writer.WriteNumber("lastId", records[^1].Id!.Value);
            writer.WriteStartArray("records");
            foreach (var record in records)
            {
                writer.WriteStartObject();
                writer.WriteNumber("id", record.Id!.Value);
                writer.WriteString("tagId", record.TagId);
                writer.WriteString("timestamp", record.Timestamp.ToUniversalTime());
                writer.WriteNumber("value", record.Value);
                writer.WriteNumber("quality", (int)record.Quality);
                writer.WriteString("createdAt", record.CreatedAt.ToUniversalTime());
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }
}
