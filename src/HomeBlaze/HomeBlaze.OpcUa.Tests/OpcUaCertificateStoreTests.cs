using HomeBlaze.Abstractions;
using HomeBlaze.OpcUa.Tests.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Server;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.OpcUa.Tests;

public class OpcUaCertificateStoreTests
{
    private static readonly string DataDirectory = Path.Combine(Path.GetTempPath(), "homeblaze-opcua-certificates");

    [Fact]
    public async Task WhenTwoClientsHaveDataFolders_ThenEachUsesItsOwnCertificateStore()
    {
        // Arrange
        var context = CreateContextWithDataFolders();
        var first = CreateClient(context);
        var second = CreateClient(context);

        // Act
        var firstConfiguration = await CreateConfigurationAsync(first);
        var secondConfiguration = await CreateConfigurationAsync(second);

        // Assert
        Assert.NotEqual(first.DataDirectoryId, second.DataDirectoryId);
        Assert.Equal(GetCertificateStorePath(first.DataDirectoryId), firstConfiguration.CertificateStoreBasePath);
        Assert.Equal(GetCertificateStorePath(second.DataDirectoryId), secondConfiguration.CertificateStoreBasePath);
    }

    [Fact]
    public async Task WhenTheClientHasNoDataFolder_ThenTheLibraryDefaultIsUsed()
    {
        // Arrange
        var client = CreateClient(InterceptorSubjectContext.Create());

        // Act
        var configuration = await CreateConfigurationAsync(client);

        // Assert
        Assert.Null(client.DataDirectoryId);
        Assert.Equal("pki", configuration.CertificateStoreBasePath);
    }

    [Fact]
    public async Task WhenTheServerHasADataFolder_ThenItsCertificateStoreIsInIt()
    {
        // Arrange
        await using var testHost = await OpcUaTestHost.StartAsync();
        var server = testHost.CreateServer("/");
        ((IInterceptorSubject)server).Context.AddFallbackContext(CreateContextWithDataFolders());

        // Act
        Assert.True(await ((IConnectorOwner<IOpcUaSubjectServer>)server).WaitUntilStartableAsync(CancellationToken.None));
        var configuration = server.CreateServerConfiguration();

        // Assert
        Assert.Equal(GetCertificateStorePath(server.DataDirectoryId), configuration.CertificateStoreBasePath);
    }

    [Theory]
    [InlineData(null, true, ServiceStatus.Error)]
    [InlineData(OpcUaTestHost.DeadServerUrl, false, ServiceStatus.Stopped)]
    public async Task WhenTheClientIsNotConfiguredOrDisabled_ThenNoDataFolderIsRequested(
        string? serverUrl, bool isEnabled, ServiceStatus expectedStatus)
    {
        // Arrange
        var provider = new TestSubjectDataDirectories(DataDirectory);
        var client = CreateClient(CreateContext(provider));
        client.ServerUrl = serverUrl ?? string.Empty;
        client.IsEnabled = isEnabled;

        // Act
        await client.StartAsync(CancellationToken.None);
        await OpcUaTestHost.WaitForStatusAsync(() => client.Status, expectedStatus);
        await client.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal(0, provider.RequestCount);
    }

    [Fact]
    public async Task WhenAStopIsRequestedWhileTheFolderIsPending_ThenTheStartIsCanceled()
    {
        // Arrange
        var provider = new TestSubjectDataDirectories(DataDirectory, neverCompletes: true);
        var client = CreateClient(CreateContext(provider));
        await client.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => provider.RequestCount == 1);

        // Act
        await client.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ServiceStatus.Stopped, client.Status);
        Assert.Null(client.Connector);
        await client.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task WhenTheConfigurationIsEditedWhileTheFolderIsPending_ThenTheStartIsRestarted()
    {
        // Arrange
        var provider = new TestSubjectDataDirectories(DataDirectory, neverCompletes: true);
        var client = CreateClient(CreateContext(provider));
        await client.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => provider.RequestCount == 1);

        // Act
        await client.ApplyConfigurationAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => provider.RequestCount == 2);
        await client.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        Assert.Equal(ServiceStatus.Stopped, client.Status);
    }

    [Fact]
    public async Task WhenTheWrapperIsStoppedWhileTheFolderIsPending_ThenTheStartIsCanceled()
    {
        // Arrange
        var provider = new TestSubjectDataDirectories(DataDirectory, neverCompletes: true);
        var client = CreateClient(CreateContext(provider));

        // Returns without the folder, so a detach is not queued behind it.
        await client.StartAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => provider.RequestCount == 1);

        // Act
        await client.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ServiceStatus.Stopped, client.Status);
    }

    private static IInterceptorSubjectContext CreateContextWithDataFolders() =>
        CreateContext(new TestSubjectDataDirectories(DataDirectory));

    private static IInterceptorSubjectContext CreateContext(ISubjectDataDirectoryProvider provider)
    {
        var context = InterceptorSubjectContext.Create();
        context.AddService(provider);
        return context;
    }

    private static OpcUaClient CreateClient(IInterceptorSubjectContext context)
    {
        var client = new OpcUaClient(NullLogger<OpcUaClient>.Instance) { ServerUrl = OpcUaTestHost.DeadServerUrl };
        ((IInterceptorSubject)client).Context.AddFallbackContext(context);
        return client;
    }

    private static async Task<OpcUaClientConfiguration> CreateConfigurationAsync(OpcUaClient client)
    {
        Assert.True(await ((IConnectorOwner<IOpcUaSubjectClientSource>)client).WaitUntilStartableAsync(CancellationToken.None));
        return client.CreateClientConfiguration();
    }

    private static string GetCertificateStorePath(string? dataDirectoryId)
    {
        Assert.NotNull(dataDirectoryId);
        return Path.Combine(DataDirectory, "Subjects", dataDirectoryId, "Pki");
    }
}
