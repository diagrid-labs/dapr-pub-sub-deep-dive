extern alias Demo7DeadLetter;
extern alias Demo7Receiver;
extern alias Demo7Sender;

using System.Net;
using System.Net.Http.Json;
using Dapr.Client;
using NSubstitute;
using Xunit;

namespace PubSubDeepDive.Tests;

public sealed class Demo7ResiliencyTests
{
    private const string PubSub = "demo7-pubsub";
    private const string Topic = "incoming-messages";

    [Fact]
    public async Task Receiver_MessageHandler_LogsTheMessageAndReturnsAccepted()
    {
        // The demo flips this handler to 503 (retry) or 429 (dead letter) on stage. As committed it accepts.
        await using var app = TestHelpers.CreateApp<Demo7Receiver::Program>();
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsync(
                "/messagehandler",
                TestHelpers.CloudEventEnvelope(new { id, timeStamp = DateTime.UtcNow }),
                TestHelpers.Token));

        Assert.Equal(HttpStatusCode.Accepted, response!.StatusCode);
        Assert.Contains($"Received message {id}.", output);
    }

    [Fact]
    public async Task DeadLetter_MessageHandler_LogsTheDeadLetterMessageAndReturnsAccepted()
    {
        await using var app = TestHelpers.CreateApp<Demo7DeadLetter::Program>();
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsync(
                "/messagehandler",
                TestHelpers.CloudEventEnvelope(new { id, timeStamp = DateTime.UtcNow }),
                TestHelpers.Token));

        Assert.Equal(HttpStatusCode.Accepted, response!.StatusCode);
        Assert.Contains($"Received deadletter message {id}.", output);
    }

    [Fact]
    public async Task Sender_Send_PublishesTheMessageAndReturnsCreatedWithTheIdAsLocation()
    {
        var daprClient = Substitute.For<DaprClient>();
        await using var app = TestHelpers.CreateApp<Demo7Sender::Program>(daprClient);
        using var client = app.CreateClient();
        var id = Guid.NewGuid();

        var response = await client.PostAsJsonAsync(
            "/send", new { id, timeStamp = DateTime.UtcNow }, TestHelpers.Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(id.ToString(), response.Headers.Location!.OriginalString);
        await daprClient.Received(1).PublishEventAsync(
            PubSub, Topic, Arg.Is<Demo7Sender::TinyMessage>(m => m.Id == id), Arg.Any<CancellationToken>());
    }
}
