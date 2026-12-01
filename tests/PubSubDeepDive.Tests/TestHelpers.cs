using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit;
using Dapr.Client;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace PubSubDeepDive.Tests;

internal static class TestHelpers
{
    /// <summary>Hosts a demo app in memory. Pass a DaprClient to replace the real one.</summary>
    public static WebApplicationFactory<TProgram> CreateApp<TProgram>(DaprClient? daprClient = null)
        where TProgram : class
    {
        return new WebApplicationFactory<TProgram>().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                if (daprClient is not null)
                {
                    services.RemoveAll<DaprClient>();
                    services.AddSingleton(daprClient);
                }
            }));
    }

    /// <summary>
    /// Wraps a payload the way the Dapr sidecar delivers it to a subscriber:
    /// a CloudEvents envelope with content type application/cloudevents+json.
    /// </summary>
    public static StringContent CloudEventEnvelope(object data)
    {
        var envelope = new Dictionary<string, object?>
        {
            ["specversion"] = "1.0",
            ["id"] = Guid.NewGuid().ToString(),
            ["type"] = "com.dapr.event.sent",
            ["source"] = "sender",
            ["datacontenttype"] = "application/json",
            ["topic"] = "test-topic",
            ["pubsubname"] = "test-pubsub",
            ["data"] = data,
        };
        return new StringContent(
            JsonSerializer.Serialize(envelope),
            Encoding.UTF8,
            "application/cloudevents+json");
    }

    /// <summary>Runs the action and returns what the app wrote to the console in the meantime.</summary>
    public static async Task<string> CaptureConsoleAsync(Func<Task> action)
    {
        var original = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            await action();
        }
        finally
        {
            Console.SetOut(original);
        }
        return writer.ToString();
    }

    public static async Task<T> ReadAsAsync<T>(HttpResponseMessage response)
    {
        return (await response.Content.ReadFromJsonAsync<T>(TestContext.Current.CancellationToken))!;
    }

    public static CancellationToken Token => TestContext.Current.CancellationToken;
}
