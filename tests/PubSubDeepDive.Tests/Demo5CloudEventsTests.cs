extern alias Demo5Receiver;
extern alias Demo5Sender;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapr.Client;
using NSubstitute;
using Xunit;

namespace PubSubDeepDive.Tests;

public sealed class Demo5CloudEventsTests
{
    private const string PubSub = "demo5-pubsub";
    private const string Topic = "incoming-messages-cloudevents";

    [Fact]
    public async Task Receiver_MessageHandler_LogsTheCloudEventTypeSourceAndPayloadAndReturnsAccepted()
    {
        // UseCloudEvents is disabled in this receiver, so the handler gets the whole envelope.
        await using var app = TestHelpers.CreateApp<Demo5Receiver::Program>();
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        var timeStamp = new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.Zero);
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsync(
                "/messagehandler",
                TestHelpers.CloudEventEnvelope(new { id, timeStamp }),
                TestHelpers.Token));

        Assert.Equal(HttpStatusCode.Accepted, response!.StatusCode);
        Assert.Contains("Received CloudEvent of type: com.dapr.event.sent from source: sender.", output);
        Assert.Contains($"Message received with ID: {id} at {timeStamp}.", output);
    }

    [Fact]
    public async Task Receiver_SubscribeEndpoint_ListsTheProgrammaticSubscription()
    {
        await using var app = TestHelpers.CreateApp<Demo5Receiver::Program>();
        using var client = app.CreateClient();

        var response = await client.GetAsync("/dapr/subscribe", TestHelpers.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var subscription = Assert.Single((await TestHelpers.ReadAsAsync<JsonElement>(response)).EnumerateArray());
        Assert.Equal(PubSub, subscription.GetProperty("pubsubName").GetString());
        Assert.Equal(Topic, subscription.GetProperty("topic").GetString());
    }

    [Fact]
    public async Task Sender_Send_PublishesTheMessageAndReturnsCreated()
    {
        var daprClient = Substitute.For<DaprClient>();
        await using var app = TestHelpers.CreateApp<Demo5Sender::Program>(daprClient);
        using var client = app.CreateClient();
        var id = Guid.NewGuid();

        var response = await client.PostAsJsonAsync(
            "/send", new { id, timeStamp = DateTimeOffset.UtcNow }, TestHelpers.Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(id, await TestHelpers.ReadAsAsync<Guid>(response));
        await daprClient.Received(1).PublishEventAsync(
            PubSub, Topic, Arg.Is<Demo5Sender::TinyMessage>(m => m.Id == id), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sender_SendWithMetadata_OverridesTheCloudEventTypeAndReturnsAccepted()
    {
        var daprClient = Substitute.For<DaprClient>();
        await using var app = TestHelpers.CreateApp<Demo5Sender::Program>(daprClient);
        using var client = app.CreateClient();
        var id = Guid.NewGuid();

        var response = await client.PostAsJsonAsync(
            "/sendwithmetadata", new { id, timeStamp = DateTimeOffset.UtcNow }, TestHelpers.Token);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(id, await TestHelpers.ReadAsAsync<Guid>(response));
        await daprClient.Received(1).PublishEventAsync(
            PubSub, Topic, Arg.Is<Demo5Sender::TinyMessage>(m => m.Id == id),
            Arg.Is<Dictionary<string, string>>(md =>
                md.Count == 1 && md["cloudevent.type"] == "special.type"),
            Arg.Any<CancellationToken>());
    }
}
