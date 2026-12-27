using HomeBlaze.Abstractions;
using HomeBlaze.OpcUa.Tests.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Server;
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

    [Fact]
    public async Task WhenTheClientIsNotConfigured_ThenNoDataFolderIsRequested()
    {
        // Arrange
        await using var testHost = await OpcUaTestHost.StartAsync();
        var client = testHost.CreateClient(serverUrl: null);
        client.DataDirectoryId = null;

        // Act
        testHost.Container.Client = client;
        await OpcUaTestHost.WaitForStatusAsync(() => client.Status, ServiceStatus.Error);

        // Assert
        Assert.Null(client.DataDirectoryId);
    }

    private static IInterceptorSubjectContext CreateContextWithDataFolders()
    {
        var context = InterceptorSubjectContext.Create();
        context.AddService<ISubjectDataDirectoryProvider>(new TestSubjectDataDirectories(DataDirectory));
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
