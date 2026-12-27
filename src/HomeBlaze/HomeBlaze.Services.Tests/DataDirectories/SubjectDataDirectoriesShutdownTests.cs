using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Services.Tests.DataDirectories;

/// <summary>
/// The data folders at the shutdown of a host with the services of the application, whose order of stops decides.
/// </summary>
public class SubjectDataDirectoriesShutdownTests : IAsyncLifetime
{
    private const string OwnerId = "0123456789abcdef0123456789abcdef";

    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("homeblaze-data-").FullName;
    private IHost? _host;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        Directory.Delete(_dataDirectory, recursive: true);
    }

    [Fact]
    public async Task WhenTheHostStops_ThenTheStopOfAnOwnerGetsItsFolder()
    {
        // Arrange
        var root = await StartHostAsync();
        var owner = root.Owner!;
        var directory = await owner.Directory.WaitAsync(TestTimeouts.Default);

        // Act
        await _host!.StopAsync();

        // Assert
        Assert.Equal(directory, await owner.DirectoryInStop.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheHostStopsWhileAnOwnerWaitsForItsFolder_ThenItStopsWithoutAnError()
    {
        // Arrange
        var root = await StartHostAsync();
        await root.Owner!.Directory.WaitAsync(TestTimeouts.Default);
        var copy = new DataFolderConsumer { DataDirectoryId = OwnerId };
        root.Copy = copy;
        await copy.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        await _host!.StopAsync();

        // Assert
        Assert.False(copy.Directory.IsCompleted);
        Assert.Null(copy.Error);
    }

    private async Task<DataFolderTestRoot> StartHostAsync()
    {
        var rootConfigurationPath = Path.Combine(_dataDirectory, "Root.json");
        await File.WriteAllTextAsync(rootConfigurationPath, $$"""
            {
              "$type": "{{typeof(DataFolderTestRoot).FullName}}",
              "owner": {
                "$type": "{{typeof(DataFolderConsumer).FullName}}",
                "dataDirectoryId": "{{OwnerId}}"
              }
            }
            """);

        // Without the defaults, which watch the configuration files.
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { [HomeBlazePaths.RootConfigurationFileKey] = rootConfigurationPath });
        builder.Services.AddLogging();
        builder.Services.AddHomeBlazeServices();

        _host = builder.Build();
        _host.Services.GetRequiredService<TypeProvider>().AddTypes([typeof(DataFolderTestRoot), typeof(DataFolderConsumer)]);
        await _host.StartAsync();

        var root = await _host.Services.GetRequiredService<RootManager>().RootLoaded.WaitAsync(TestTimeouts.Default);
        return Assert.IsType<DataFolderTestRoot>(root);
    }
}
