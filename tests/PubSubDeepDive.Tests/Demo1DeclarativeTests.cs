extern alias Demo1Receiver;
extern alias Demo1Sender;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapr.Client;
using NSubstitute;
using Xunit;

namespace PubSubDeepDive.Tests;

public sealed class Demo1DeclarativeTests
{
    private const string PubSub = "demo1-pubsub";
    private const string Topic = "incoming-messages";

    [Fact]
    public async Task Receiver_MessageHandler_LogsTheMessageAndReturnsAccepted()
    {
        await using var app = TestHelpers.CreateApp<Demo1Receiver::Program>();
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsync(
                "/messagehandler",
                TestHelpers.CloudEventEnvelope(new { id, timeStamp = DateTimeOffset.UtcNow }),
                TestHelpers.Token));

        Assert.Equal(HttpStatusCode.Accepted, response!.StatusCode);
        Assert.Contains($"Received message {id}.", output);
    }

    [Fact]
    public async Task Sender_Send_PublishesTheMessageToTheTopicAndReturnsAccepted()
    {
        var daprClient = Substitute.For<DaprClient>();
        await using var app = TestHelpers.CreateApp<Demo1Sender::Program>(daprClient);
        using var client = app.CreateClient();
        var id = Guid.NewGuid();

        var response = await client.PostAsJsonAsync(
            "/send", new { id, timeStamp = DateTimeOffset.UtcNow }, TestHelpers.Token);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(id, await TestHelpers.ReadAsAsync<Guid>(response));
        await daprClient.Received(1).PublishEventAsync(
            PubSub, Topic, Arg.Is<Demo1Sender::TinyMessage>(m => m.Id == id), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sender_SendAsBytes_PublishesTheSerializedMessageAndReturnsAccepted()
    {
        var daprClient = Substitute.For<DaprClient>();
        byte[]? published = null;
        await daprClient.PublishByteEventAsync(
            PubSub, Topic,
            Arg.Do<ReadOnlyMemory<byte>>(data => published = data.ToArray()),
            Arg.Any<string>(), Arg.Any<Dictionary<string, string>>(), Arg.Any<CancellationToken>());
        await using var app = TestHelpers.CreateApp<Demo1Sender::Program>(daprClient);
        using var client = app.CreateClient();
        var id = Guid.NewGuid();

        var response = await client.PostAsJsonAsync(
            "/sendasbytes", new { id, timeStamp = DateTimeOffset.UtcNow }, TestHelpers.Token);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.NotNull(published);
        using var json = JsonDocument.Parse(published!);
        Assert.Equal(id, json.RootElement.GetProperty("Id").GetGuid());
    }
}
