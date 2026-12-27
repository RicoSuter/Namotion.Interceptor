using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Messaging;
using HomeBlaze.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Lifecycle;
using Xunit;

namespace HomeBlaze.OpcUa.Tests;

/// <summary>
/// The wrappers in a storage of the application: a real root manager loads a root storage, which saves the
/// data folder ids.
/// </summary>
public class OpcUaStorageTests
{
    [Fact]
    public async Task WhenAClientFileWithoutAnIdIsEditedSoThatItStarts_ThenTheIdIsSavedInTheFile()
    {
        // Arrange
        var dataDirectory = Directory.CreateTempSubdirectory("homeblaze-opcua-tests-").FullName;
        var storageDirectory = Directory.CreateTempSubdirectory("homeblaze-opcua-tests-").FullName;
        var clientPath = Path.Combine(storageDirectory, "Client.json");
        await File.WriteAllTextAsync(clientPath, SerializeClient(isEnabled: false));

        var rootConfigurationPath = Path.Combine(dataDirectory, "Root.json");
        await File.WriteAllTextAsync(rootConfigurationPath, $$"""
            {
              "$type": "{{typeof(FluentStorageContainer).FullName}}",
              "storageType": "disk",
              "connectionString": {{JsonSerializer.Serialize(storageDirectory)}},
              "enableFileWatching": true
            }
            """);

        var services = new ServiceCollection();
        var context = SubjectContextFactory.Create(services);
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(FluentStorageContainer), typeof(OpcUaClient)]);
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["HomeBlaze:RootConfigFile"] = rootConfigurationPath })
            .Build());
        services.AddSingleton(typeProvider);
        services.AddSingleton<SubjectTypeRegistry>();
        services.AddSingleton(context);
        services.AddSingleton<SubjectFactory>();
        services.AddSingleton<ConfigurableSubjectSerializer>();
        services.AddSingleton<EventBus>();
        services.AddSingleton<RootManager>();
        services.AddSingleton(provider => new SubjectPathResolver(context, () => provider.GetRequiredService<RootManager>().Root));
        services.AddSingleton<Storage.Internal.MarkdownContentParser>();

        await using var serviceProvider = services.BuildServiceProvider();
        var rootManager = serviceProvider.GetRequiredService<RootManager>();
        var hostingHandler = context.GetServices<ILifecycleHandler>().OfType<IHostedService>().Single();
        await hostingHandler.StartAsync(CancellationToken.None);

        try
        {
            await rootManager.StartAsync(CancellationToken.None);
            var storage = Assert.IsType<FluentStorageContainer>(await rootManager.RootLoaded.WaitAsync(TestTimeouts.Default));
            await storage.InitialLoad.WaitAsync(TestTimeouts.Default);
            var client = Assert.IsType<OpcUaClient>(storage.Children["Client"]);
            Assert.Null(client.DataDirectoryId);

            // Act
            await File.WriteAllTextAsync(clientPath, SerializeClient(isEnabled: true));

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => client.Status is ServiceStatus.Running or ServiceStatus.Error,
                message: "The edited client did not start.");
            Assert.True(client.Status == ServiceStatus.Running, client.StatusMessage);
            Assert.NotNull(client.DataDirectoryId);

            await AsyncTestHelpers.WaitUntilAsync(
                () => File.ReadAllText(clientPath).Contains($"\"dataDirectoryId\": \"{client.DataDirectoryId}\""),
                message: "The id was not saved in the file.");

            Assert.Same(client, storage.Children["Client"]);
        }
        finally
        {
            // In the order of the host.
            await hostingHandler.StopAsync(CancellationToken.None);
            await rootManager.StopAsync(CancellationToken.None);
            await rootManager.StoppedAsync(CancellationToken.None);
            (rootManager.Root as IDisposable)?.Dispose();
            Directory.Delete(storageDirectory, recursive: true);
            Directory.Delete(dataDirectory, recursive: true);
        }
    }

    private static string SerializeClient(bool isEnabled) => $$"""
        {
          "$type": "{{typeof(OpcUaClient).FullName}}",
          "serverUrl": "{{OpcUaTestHost.DeadServerUrl}}",
          "isEnabled": {{(isEnabled ? "true" : "false")}}
        }
        """;
}
