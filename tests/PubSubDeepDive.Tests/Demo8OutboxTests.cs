extern alias Demo8Receiver;
extern alias Demo8Sender;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapr.Client;
using NSubstitute;
using Xunit;

namespace PubSubDeepDive.Tests;

public sealed class Demo8OutboxTests
{
    private const string StateStore = "demo8-statestore";

    [Fact]
    public async Task Receiver_MessageHandler_LogsTheMessageAndReturnsAccepted()
    {
        await using var app = TestHelpers.CreateApp<Demo8Receiver::Program>();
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
    public async Task Sender_Save_UpsertsTheMessageInOneStateTransactionAndReturnsCreated()
    {
        var daprClient = Substitute.For<DaprClient>();
        IReadOnlyList<StateTransactionRequest>? operations = null;
        await daprClient.ExecuteStateTransactionAsync(
            StateStore,
            Arg.Do<IReadOnlyList<StateTransactionRequest>>(ops => operations = ops),
            Arg.Any<IReadOnlyDictionary<string, string>>(),
            Arg.Any<CancellationToken>());
        await using var app = TestHelpers.CreateApp<Demo8Sender::Program>(daprClient);
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        HttpResponseMessage? response = null;

        var output = await TestHelpers.CaptureConsoleAsync(async () =>
            response = await client.PostAsJsonAsync(
                "/save", new { id, timeStamp = DateTime.UtcNow }, TestHelpers.Token));

        Assert.Equal(HttpStatusCode.Created, response!.StatusCode);
        Assert.Equal(id, await TestHelpers.ReadAsAsync<Guid>(response));
        Assert.Contains($"State transaction executed {id}.", output);
        var operation = Assert.Single(operations!);
        Assert.Equal(id.ToString(), operation.Key);
        Assert.Equal(StateOperationType.Upsert, operation.OperationType);
        Assert.Equal("application/json", operation.Metadata!["contentType"]);
        Assert.Equal("application/json", operation.Metadata["datacontenttype"]);
        using var saved = JsonDocument.Parse(operation.Value!);
        Assert.Equal(id, saved.RootElement.GetProperty("Id").GetGuid());
    }
}
