extern alias Demo2Receiver;
extern alias Demo2Sender;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapr.Client;
using NSubstitute;
using Xunit;

namespace PubSubDeepDive.Tests;

public sealed class Demo2ProgrammaticTests
{
    private const string PubSub = "demo2-pubsub";
    private const string Topic = "incoming-messages-programmatic";

    [Fact]
    public async Task Receiver_MessageHandler_LogsTheMessageAndReturnsAccepted()
    {
        await using var app = TestHelpers.CreateApp<Demo2Receiver::Program>();
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsync(
                "/messagehandler",
                TestHelpers.CloudEventEnvelope(new { id, timeStamp = DateTimeOffset.UtcNow }),
                TestHelpers.Token));

        Assert.Equal(HttpStatusCode.Accepted, response!.StatusCode);
        Assert.Contains($"Received message {id} via programmatic subscription.", output);
    }

    [Fact]
    public async Task Receiver_SubscribeEndpoint_ListsTheProgrammaticSubscription()
    {
        await using var app = TestHelpers.CreateApp<Demo2Receiver::Program>();
        using var client = app.CreateClient();

        var response = await client.GetAsync("/dapr/subscribe", TestHelpers.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var subscriptions = await TestHelpers.ReadAsAsync<JsonElement>(response);
        var subscription = Assert.Single(subscriptions.EnumerateArray());
        Assert.Equal(PubSub, subscription.GetProperty("pubsubName").GetString());
        Assert.Equal(Topic, subscription.GetProperty("topic").GetString());
        Assert.Equal("messagehandler", subscription.GetProperty("route").GetString());
    }

    [Fact]
    public async Task Sender_Send_PublishesTheMessageToTheTopicAndReturnsAccepted()
    {
        var daprClient = Substitute.For<DaprClient>();
        await using var app = TestHelpers.CreateApp<Demo2Sender::Program>(daprClient);
        using var client = app.CreateClient();
        var id = Guid.NewGuid();

        var response = await client.PostAsJsonAsync(
            "/send", new { id, timeStamp = DateTimeOffset.UtcNow }, TestHelpers.Token);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(id, await TestHelpers.ReadAsAsync<Guid>(response));
        await daprClient.Received(1).PublishEventAsync(
            PubSub, Topic, Arg.Is<Demo2Sender::TinyMessage>(m => m.Id == id), Arg.Any<CancellationToken>());
    }
}
