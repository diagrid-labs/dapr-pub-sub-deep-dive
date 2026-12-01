extern alias Demo6Receiver1;
extern alias Demo6Receiver2;
extern alias Demo6Sender;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapr.Client;
using NSubstitute;
using Xunit;

namespace PubSubDeepDive.Tests;

// The routing rules themselves live in Resources/subscription.yaml (receiver2) and in the
// [Topic] attributes (receiver1). Dapr evaluates them, so the smoke run covers which message
// reaches which receiver. These tests cover what each handler does once it is reached.
public sealed class Demo6RoutingTests
{
    private const string PubSub = "demo6-pubsub";
    private const string Topic = "incoming-messages-routing";

    private static object Message(Guid id, string type, int amount = 0) =>
        new { id, timeStamp = DateTime.UtcNow, type, amount };

    [Fact]
    public async Task Receiver1_HandleType1_LogsTheMessageAndReturnsAccepted()
    {
        await using var app = TestHelpers.CreateApp<Demo6Receiver1::Program>();
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsync(
                "/handletype1",
                TestHelpers.CloudEventEnvelope(Message(id, "dapr.demo.type1")),
                TestHelpers.Token));

        Assert.Equal(HttpStatusCode.Accepted, response!.StatusCode);
        Assert.Contains($"Type1 - Received message {id}: dapr.demo.type1.", output);
    }

    [Fact]
    public async Task Receiver1_HandleLargeAmount_LogsTheMessageAndReturnsAccepted()
    {
        await using var app = TestHelpers.CreateApp<Demo6Receiver1::Program>();
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsync(
                "/handlelargeamount",
                TestHelpers.CloudEventEnvelope(Message(id, "dapr.demo.type1", 100)),
                TestHelpers.Token));

        Assert.Equal(HttpStatusCode.Accepted, response!.StatusCode);
        Assert.Contains($"Large amount - Received message {id}: dapr.demo.type1.", output);
    }

    [Fact]
    public async Task Receiver1_SubscribeEndpoint_ListsTheRulesWithTheHigherPriorityRuleFirst()
    {
        await using var app = TestHelpers.CreateApp<Demo6Receiver1::Program>();
        using var client = app.CreateClient();

        var response = await client.GetAsync("/dapr/subscribe", TestHelpers.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var subscription = Assert.Single((await TestHelpers.ReadAsAsync<JsonElement>(response)).EnumerateArray());
        Assert.Equal(PubSub, subscription.GetProperty("pubsubName").GetString());
        Assert.Equal(Topic, subscription.GetProperty("topic").GetString());
        var rules = subscription.GetProperty("routes").GetProperty("rules").EnumerateArray()
            .Select(r => (Match: r.GetProperty("match").GetString()!, Path: r.GetProperty("path").GetString()!))
            .ToList();
        Assert.Equal(
            new[]
            {
                ("event.data.type == \"dapr.demo.type1\" && event.data.amount > 10", "handlelargeamount"),
                ("event.data.type == \"dapr.demo.type1\"", "handletype1"),
            },
            rules);
    }

    [Fact]
    public async Task Receiver2_HandleType2_LogsTheMessageAndReturnsAccepted()
    {
        await using var app = TestHelpers.CreateApp<Demo6Receiver2::Program>();
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsync(
                "/handletype2",
                TestHelpers.CloudEventEnvelope(Message(id, "dapr.demo.type2")),
                TestHelpers.Token));

        Assert.Equal(HttpStatusCode.Accepted, response!.StatusCode);
        Assert.Contains($"Type2 - Received message {id}: dapr.demo.type2.", output);
    }

    [Fact]
    public async Task Sender_Send_PublishesTheMessageToTheTopicAndReturnsAccepted()
    {
        var daprClient = Substitute.For<DaprClient>();
        await using var app = TestHelpers.CreateApp<Demo6Sender::Program>(daprClient);
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsJsonAsync(
                "/send", Message(id, "dapr.demo.type1", 100), TestHelpers.Token));

        Assert.Equal(HttpStatusCode.Accepted, response!.StatusCode);
        Assert.Equal(id, await TestHelpers.ReadAsAsync<Guid>(response));
        Assert.Contains($"Sent message {id} with type dapr.demo.type1.", output);
        await daprClient.Received(1).PublishEventAsync(
            PubSub, Topic,
            Arg.Is<Demo6Sender::TinyMessage>(m => m.Id == id && m.Type == "dapr.demo.type1" && m.Amount == 100),
            Arg.Any<CancellationToken>());
    }
}
