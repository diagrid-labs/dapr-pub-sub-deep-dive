extern alias Demo4Receiver1;
extern alias Demo4Receiver2;
extern alias Demo4Sender;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapr.Client;
using NSubstitute;
using Xunit;

namespace PubSubDeepDive.Tests;

public sealed class Demo4BulkTests
{
    private const string PubSub = "demo4-pubsub";
    private const string Topic = "incoming-messages-bulk";

    [Fact]
    public async Task Receiver1_MessageHandler_LogsTheMessageAndReturnsAccepted()
    {
        await using var app = TestHelpers.CreateApp<Demo4Receiver1::Program>();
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
    public async Task Receiver2_BulkMessageHandler_LogsTheCountAndAcknowledgesEveryEntry()
    {
        await using var app = TestHelpers.CreateApp<Demo4Receiver2::Program>();
        using var client = app.CreateClient();
        var bulk = new
        {
            topic = Topic,
            pubsubName = PubSub,
            entries = new[] { "entry-1", "entry-2", "entry-3" }.Select(entryId => new
            {
                entryId,
                @event = new { id = Guid.NewGuid(), timeStamp = DateTime.UtcNow, type = "dapr.demo.type1", amount = 1 },
                contentType = "application/json",
            }),
        };
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsJsonAsync("/messagehandler", bulk, TestHelpers.Token));

        Assert.Equal(HttpStatusCode.OK, response!.StatusCode);
        Assert.Contains("Received 3 messages.", output);
        var body = await TestHelpers.ReadAsAsync<JsonElement>(response);
        var statuses = body.GetProperty("statuses").EnumerateArray().ToList();
        Assert.Equal(new[] { "entry-1", "entry-2", "entry-3" },
            statuses.Select(s => s.GetProperty("entryId").GetString()));
        Assert.All(statuses, s => Assert.Equal("SUCCESS", s.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task Receiver2_SubscribeEndpoint_ListsTheBulkSubscription()
    {
        await using var app = TestHelpers.CreateApp<Demo4Receiver2::Program>();
        using var client = app.CreateClient();

        var response = await client.GetAsync("/dapr/subscribe", TestHelpers.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var subscriptions = await TestHelpers.ReadAsAsync<JsonElement>(response);
        var subscription = Assert.Single(subscriptions.EnumerateArray());
        Assert.Equal(PubSub, subscription.GetProperty("pubsubName").GetString());
        Assert.Equal(Topic, subscription.GetProperty("topic").GetString());
        var bulkSubscribe = subscription.GetProperty("bulkSubscribe");
        Assert.True(bulkSubscribe.GetProperty("enabled").GetBoolean());
        Assert.Equal(50, bulkSubscribe.GetProperty("maxMessagesCount").GetInt32());
        Assert.Equal(500, bulkSubscribe.GetProperty("maxAwaitDurationMs").GetInt32());
    }

    [Fact]
    public async Task Sender_Send_BulkPublishesTheMessagesAndReturnsAcceptedWithTheIds()
    {
        var daprClient = Substitute.For<DaprClient>();
        daprClient.BulkPublishEventAsync(
                PubSub, Topic, Arg.Any<IReadOnlyList<Demo4Sender::TinyMessage>>(),
                Arg.Any<Dictionary<string, string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new BulkPublishResponse<Demo4Sender::TinyMessage>(
                new List<BulkPublishResponseFailedEntry<Demo4Sender::TinyMessage>>())));
        await using var app = TestHelpers.CreateApp<Demo4Sender::Program>(daprClient);
        using var client = app.CreateClient();
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsJsonAsync(
                "/send", ids.Select(id => new { id, timeStamp = DateTimeOffset.UtcNow }), TestHelpers.Token));

        Assert.Equal(HttpStatusCode.Accepted, response!.StatusCode);
        Assert.Equal(ids, await TestHelpers.ReadAsAsync<Guid[]>(response));
        Assert.Contains("Published multiple events!", output);
        await daprClient.Received(1).BulkPublishEventAsync(
            PubSub, Topic,
            Arg.Is<IReadOnlyList<Demo4Sender::TinyMessage>>(m => m.Select(x => x.Id).SequenceEqual(ids)),
            Arg.Any<Dictionary<string, string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sender_Send_WhenEntriesFailReturnsBadRequestWithTheFailedEntryIds()
    {
        var daprClient = Substitute.For<DaprClient>();
        var failed = new BulkPublishResponseFailedEntry<Demo4Sender::TinyMessage>(
            new BulkPublishEntry<Demo4Sender::TinyMessage>("entry-7", null!, "application/json"),
            "broker unavailable");
        daprClient.BulkPublishEventAsync(
                PubSub, Topic, Arg.Any<IReadOnlyList<Demo4Sender::TinyMessage>>(),
                Arg.Any<Dictionary<string, string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new BulkPublishResponse<Demo4Sender::TinyMessage>(
                new List<BulkPublishResponseFailedEntry<Demo4Sender::TinyMessage>> { failed })));
        await using var app = TestHelpers.CreateApp<Demo4Sender::Program>(daprClient);
        using var client = app.CreateClient();
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsJsonAsync(
                "/send", new[] { new { id = Guid.NewGuid(), timeStamp = DateTimeOffset.UtcNow } }, TestHelpers.Token));

        Assert.Equal(HttpStatusCode.BadRequest, response!.StatusCode);
        Assert.Contains("Some events failed to be published!", output);
        Assert.Contains("EntryId : entry-7 Error message : broker unavailable", output);
        Assert.Equal(
            "Some events failed to be published! Failed Entries: entry-7",
            await TestHelpers.ReadAsAsync<string>(response));
    }
}
