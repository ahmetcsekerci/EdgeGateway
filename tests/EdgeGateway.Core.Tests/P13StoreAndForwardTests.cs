using System.Net;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Workers;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P13StoreAndForwardTests
{
    [Fact]
    public async Task Matching_remote_ack_completes_delivery_and_sends_idempotency_key()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler(request =>
        {
            captured = request;
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Headers.Add(HttpStoreAndForwardTarget.AckLastIdHeader, "11");
            return response;
        });
        using var client = new HttpClient(handler);
        var target = new HttpStoreAndForwardTarget(client, new Uri("https://collector.example/ingest"));

        var result = await target.PushAsync(Records());

        Assert.True(result.Success);
        Assert.Equal("sensor-10-11-2", captured!.Headers.GetValues(HttpStoreAndForwardTarget.BatchIdHeader).Single());
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Http_200_without_matching_ack_does_not_advance_delivery()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = new HttpClient(handler);
        var target = new HttpStoreAndForwardTarget(client, new Uri("https://collector.example/ingest"));

        var result = await target.PushAsync(Records());

        Assert.False(result.Success);
        Assert.Contains(HttpStoreAndForwardTarget.AckLastIdHeader, result.ErrorMessage);
    }

    [Fact]
    public async Task Transient_failure_is_retried_with_same_batch_identity()
    {
        var batchIds = new List<string>();
        var handler = new StubHandler(request =>
        {
            batchIds.Add(request.Headers.GetValues(HttpStoreAndForwardTarget.BatchIdHeader).Single());
            if (batchIds.Count == 1) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Headers.Add(HttpStoreAndForwardTarget.AckLastIdHeader, "11");
            return response;
        });
        using var client = new HttpClient(handler);
        var target = new HttpStoreAndForwardTarget(client, new Uri("https://collector.example/ingest"));

        var result = await target.PushAsync(Records());

        Assert.True(result.Success);
        Assert.Equal(2, handler.RequestCount);
        Assert.Single(batchIds.Distinct());
    }

    [Fact]
    public async Task Out_of_order_batch_is_rejected_before_network_io()
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("network should not be called"));
        using var client = new HttpClient(handler);
        var target = new HttpStoreAndForwardTarget(client, new Uri("https://collector.example/ingest"));
        var records = Records();
        records.Reverse();

        var result = await target.PushAsync(records);

        Assert.False(result.Success);
        Assert.Equal(0, handler.RequestCount);
    }

    private static List<SensorRecord> Records() =>
    [
        new() { Id = 10, TagId = "A", Timestamp = DateTimeOffset.UtcNow, Value = 1, Quality = Quality.Good, CreatedAt = DateTimeOffset.UtcNow },
        new() { Id = 11, TagId = "B", Timestamp = DateTimeOffset.UtcNow, Value = 2, Quality = Quality.Good, CreatedAt = DateTimeOffset.UtcNow },
    ];

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(handler(request));
        }
    }
}
