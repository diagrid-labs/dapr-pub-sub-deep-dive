extern alias Demo3Receiver;
extern alias Demo3Sender;

using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using Dapr.Client;
using Dapr.Messaging.PublishSubscribe;
using NSubstitute;
using Xunit;

namespace PubSubDeepDive.Tests;

public sealed class Demo3StreamingTests
{
    private const string PubSub = "demo3-pubsub";
    private const string Topic = "incoming-messages-streaming";

    // The streaming receiver subscribes at startup (and then waits for a minute) instead of
    // exposing an HTTP endpoint. Its message handler is a local function in the top-level
    // statements, so call it through reflection rather than starting the app.
    private static MethodInfo FindHandler() =>
        typeof(Demo3Receiver::Program)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Single(m => m.Name.Contains("HandleMessageAsync"));

    [Fact]
    public async Task Receiver_HandleMessage_LogsThePayloadAndAcknowledgesTheMessage()
    {
        var handler = FindHandler();
        var payload = "{\"id\":\"6f9619ff-8b86-d011-b42d-00c04fc964ff\"}";
        var message = new TopicMessage(
            "1", "sender", "com.dapr.event.sent", "1.0", "application/json", Topic, PubSub)
        {
            Data = new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(payload)),
        };
        TopicResponseAction? action = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            action = await (Task<TopicResponseAction>)handler.Invoke(
                null, new object[] { message, CancellationToken.None })!);

        Assert.Equal(TopicResponseAction.Success, action);
        Assert.Contains($"Received {payload} via streaming subscription.", output);
    }

    [Fact]
    public async Task Sender_Send_PublishesTheMessageToTheTopicAndReturnsAccepted()
    {
        var daprClient = Substitute.For<DaprClient>();
        await using var app = TestHelpers.CreateApp<Demo3Sender::Program>(daprClient);
        using var client = app.CreateClient();
        var id = Guid.NewGuid();

        var response = await client.PostAsJsonAsync(
            "/send", new { id, timeStamp = DateTimeOffset.UtcNow }, TestHelpers.Token);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(id, await TestHelpers.ReadAsAsync<Guid>(response));
        await daprClient.Received(1).PublishEventAsync(
            PubSub, Topic, Arg.Is<Demo3Sender::TinyMessage>(m => m.Id == id), Arg.Any<CancellationToken>());
    }
}
