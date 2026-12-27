using System.Text;
using HomeBlaze.Samples;
using HomeBlaze.Services;
using HomeBlaze.Storage.Files;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// Tests that a JSON file whose type cannot be created is an <see cref="UnknownSubject"/> placeholder, which the storage
/// replaces once its file gives the real subject, and that the storage holds startup open until its first pass has loaded its files.
/// </summary>
public class FluentStorageContainerUpgradeTests : StorageTestBase
{
    private const string MotorJson = """{ "$type": "HomeBlaze.Samples.Motor" }""";

    [Theory]
    [InlineData("""{ "$type": "HomeBlaze.Samples.Motorr" }""", "HomeBlaze.Samples.Motorr", UnknownSubject.TypeNotLoadedReason)]
    [InlineData("""{ "$type": "HomeBlaze.Samples.Motor", """, "", "Invalid JSON")]
    public async Task WhenPlaceholderIsRewrittenWithAKnownType_ThenItIsRecreated(string content, string typeName, string reasonStart)
    {
        // Arrange
        WriteFile("Motor1.json", content);
        var storage = await ConnectAsync();
        var placeholder = Assert.IsType<UnknownSubject>(storage.Children["Motor1"]);
        Assert.Equal(typeName, placeholder.TypeName);
        Assert.StartsWith(reasonStart, placeholder.Reason);

        // Act
        await placeholder.WriteAsync(ToStream(MotorJson), CancellationToken.None);

        // Assert
        Assert.IsType<Motor>(storage.Children["Motor1"]);
    }

    [Fact]
    public async Task WhenPlaceholderIsRewrittenWithAnotherUnknownType_ThenInstanceIsKeptAndUpdated()
    {
        // Arrange
        WriteFile("Sensor1.json", """{ "$type": "MyCompany.Sensor" }""");
        var storage = await ConnectAsync();
        var placeholder = Assert.IsType<UnknownSubject>(storage.Children["Sensor1"]);

        // Act
        await placeholder.WriteAsync(ToStream("""{ "$type": "MyCompany.OtherSensor" }"""), CancellationToken.None);

        // Assert
        Assert.Same(placeholder, storage.Children["Sensor1"]);
        Assert.Equal("MyCompany.OtherSensor", placeholder.TypeName);
    }

    [Fact]
    public async Task WhenStorageStarts_ThenStartupStaysOpenUntilItsFirstPassFinished()
    {
        // Arrange
        WriteFile("Motor1.json", MotorJson);
        PausableStore? client = null;
        Task? listingReached = null;
        var storage = CreateStorage(configure: container => container.ClientDecorator = inner =>
        {
            client = new PausableStore(inner);
            listingReached = client.PauseNext(nameof(PausableStore.ListObjects));
            return client;
        });
        var gate = Context!.GetService<StartupGate>();
        gate.CompleteRootLoad();

        // Act
        var host = await StartHostAsync();
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref listingReached) is not null);
            await listingReached!;

            // Assert
            Assert.False(gate.Completed.IsCompleted);
            client!.Release();
            await gate.Completed.WaitAsync(TestTimeouts.Default);
            Assert.IsType<Motor>(storage.Children["Motor1"]);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    // The hosted service handler of the context. Started, it starts the storage and the subjects that are hosted services.
    private async Task<IHostedService> StartHostAsync()
    {
        var host = Context!.GetServices<ILifecycleHandler>().OfType<IHostedService>().Single();
        await host.StartAsync(CancellationToken.None);
        return host;
    }

    private static MemoryStream ToStream(string content) => new(Encoding.UTF8.GetBytes(content));
}
