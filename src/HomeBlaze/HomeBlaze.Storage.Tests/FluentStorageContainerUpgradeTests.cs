using HomeBlaze.Samples;
using HomeBlaze.Services;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// Tests that the storage holds startup open until its first pass has loaded its files.
/// </summary>
public class FluentStorageContainerUpgradeTests : StorageTestBase
{
    private const string MotorJson = """{ "$type": "HomeBlaze.Samples.Motor" }""";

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
}
