using System.Collections.Concurrent;
using System.Net;
using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Networking;
using Namotion.Devices.Networking.Tests.Testing;
using Namotion.Devices.UniFi.Client;
using Namotion.Devices.UniFi.KnownClients;
using Namotion.Devices.UniFi.Setup;
using Namotion.Devices.UniFi.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Connection;

public class UniFiConsoleLoopTests
{
    private const string ApiKey = "test-api-key";
    private const string HostAddress = "192.0.2.1";
    private const string ApiKeyRejectedMessage = "API key rejected. Check the key and that its admin still exists.";
    private const string OtherSiteId = "3f1c1b8e-8f0e-4a43-9d38-2f8b8c1d7e55";
    private const string UnauthorizedBody = """{"statusCode":401,"code":"api.authentication.missing-credentials","message":"Missing credentials"}""";
    private const string StoredClientMac = "BB:00:00:00:00:01";
    private const string OtherStoredClientMac = "BB:00:00:00:00:02";

    private static readonly Guid SiteId = Fixtures.GetId("siteId");
    private static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);

    private static readonly string TwoSites = $$"""
        {"offset":0,"limit":200,"count":2,"totalCount":2,"data":[
          {"id":"{{SiteId}}","internalReference":"default","name":"Site 01"},
          {"id":"{{OtherSiteId}}","internalReference":"second","name":"Site 02"}]}
        """;

    [Fact]
    public async Task WhenNoHostAddressIsConfigured_ThenTheConsoleIsStoppedWithoutContactingIt()
    {
        // Arrange
        await using var test = new TestConsole(_ => Fixtures.CreateHandler());
        test.Console.HostAddress = " ";

        // Act
        await test.StartAsync();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Console.StatusMessage == "No host address configured",
            message: "The console should report the missing host address.");
        Assert.Equal(ServiceStatus.Stopped, test.Console.Status);
        Assert.Equal(0, test.ConnectionCount);
    }

    [Fact]
    public async Task WhenNoApiKeyIsConfigured_ThenStatusIsErrorWithoutContactingTheConsole()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        await using var test = new TestConsole(_ => handler);
        test.Console.ApiKey = null;

        // Act
        await test.StartAsync();

        // Assert
        await test.WaitForErrorAsync("No API key configured.");
        Assert.Equal(0, test.ConnectionCount);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("https://unifi.local")]
    [InlineData("fe80::1%eth0")]
    public async Task WhenTheHostAddressIsInvalid_ThenStatusIsErrorAndNothingIsRetried(string hostAddress)
    {
        // Arrange
        await using var test = new TestConsole(_ => Fixtures.CreateHandler());
        test.Console.HostAddress = hostAddress;

        // Act
        await test.StartAsync();

        // Assert
        await test.WaitForErrorAsync(UniFiConnectionCheck.InvalidHostAddressMessage);
        Assert.Equal(0, test.ConnectionCount);
        Assert.Equal(0, test.Time.TimerCount);
    }

    [Fact]
    public async Task WhenTheConsoleAnswers401_ThenStatusIsErrorApiKeyRejected()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override("/info", HttpStatusCode.Unauthorized, UnauthorizedBody);
        await using var test = new TestConsole(_ => handler);

        // Act
        await test.StartAsync();

        // Assert
        await test.WaitForErrorAsync(ApiKeyRejectedMessage);
        Assert.False(test.Console.IsConnected);
        Assert.All(handler.Requests, request => Assert.EndsWith("/v1/info", request.Path, StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheConsoleAnswers_ThenItRunsWithDevicesClientsNetworksAndWifiNetworks()
    {
        // Arrange
        await using var test = new TestConsole(_ => Fixtures.CreateHandler());

        // Act
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Assert
        Assert.Equal(ServiceStatus.Running, test.Console.Status);
        Assert.True(test.Console.IsConnected);
        Assert.Null(test.Console.StatusMessage);
        Assert.NotEmpty(test.Console.Devices);
        Assert.NotEmpty(test.Console.Clients);
        Assert.NotEmpty(test.Console.Networks);
        Assert.NotEmpty(test.Console.WifiNetworks);
        Assert.False(string.IsNullOrEmpty(test.Console.ApplicationVersion));
    }

    [Fact]
    public async Task WhenAPollFails_ThenPresenceKeepsItsLastValueAndStatusSaysStale()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        await using var test = new TestConsole(_ => handler);
        await test.StartAsync();
        await test.WaitForTimerAsync(1);
        var client = test.Console.Clients.Values.First(candidate => candidate.IsPresent == true);
        handler.Fail($"/sites/{SiteId}/clients", new HttpRequestException("The console is unreachable."));

        // Act
        test.Time.Advance(PollingInterval);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Console.StatusMessage?.StartsWith("Data may be stale (1 of 3)", StringComparison.Ordinal) == true,
            message: "The console should report stale data.");
        Assert.Contains("The console is unreachable.", test.Console.StatusMessage);
        Assert.True(client.IsPresent);
        Assert.Equal(ServiceStatus.Running, test.Console.Status);
    }

    [Fact]
    public async Task WhenThreePollsFail_ThenTheConnectionIsResetAndRetriedAfterRetryInterval()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        await using var test = new TestConsole(_ => handler);
        await test.StartAsync();
        await test.WaitForTimerAsync(1);
        var clientsPath = $"/sites/{SiteId}/clients";
        handler.Fail(clientsPath, new HttpRequestException("The console is unreachable."));

        // Act
        test.Time.Advance(PollingInterval);
        await test.WaitForTimerAsync(2);
        test.Time.Advance(PollingInterval);
        await test.WaitForTimerAsync(3);
        test.Time.Advance(PollingInterval);
        await test.WaitForTimerAsync(4);

        // Assert
        Assert.Equal(ServiceStatus.Error, test.Console.Status);
        Assert.Contains("The console is unreachable.", test.Console.StatusMessage);
        Assert.False(test.Console.IsConnected);
        Assert.Equal(1, test.ConnectionCount);

        handler.Reset(clientsPath);
        test.Time.Advance(RetryInterval - TimeSpan.FromSeconds(1));
        Assert.Equal(1, test.ConnectionCount);

        test.Time.Advance(TimeSpan.FromSeconds(1));
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.ConnectionCount == 2 && test.Console.IsConnected && test.Console.StatusMessage is null,
            message: "The console should reconnect after the retry interval.");
    }

    [Fact]
    public async Task WhenNoPinIsConfigured_ThenThePresentedKeyIsTrustedAndWrittenToPublicKeyPin()
    {
        // Arrange
        await using var fake = await FakeUniFiConsole.StartAsync();
        await using var test = TestConsole.ForFake(fake, publicKeyPin: null);
        var writer = new TestConfigurationWriter(InterceptorSubjectContext.Create().WithParents()) { Console = test.Console };

        // Act
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Assert
        Assert.Equal(fake.PublicKeyPin, test.Console.PublicKeyPin);
        Assert.Equal(1, writer.WriteCount);
        Assert.Null(test.Console.StatusMessage);
        Assert.Null(test.Console.PresentedPublicKeyPin);
    }

    [Fact]
    public async Task WhenNoPinIsConfiguredAndNothingCanSaveIt_ThenThePresentedKeyIsTrustedWithAWarning()
    {
        // Arrange
        await using var fake = await FakeUniFiConsole.StartAsync();
        await using var test = TestConsole.ForFake(fake, publicKeyPin: null);

        // Act
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Assert
        Assert.Equal(fake.PublicKeyPin, test.Console.PublicKeyPin);
        Assert.Equal(ServiceStatus.Running, test.Console.Status);
        Assert.Contains("could not be saved", test.Console.StatusMessage);
    }

    [Fact]
    public async Task WhenThePresentedKeyDiffersFromThePin_ThenStatusIsErrorAndThePresentedKeyIsShown()
    {
        // Arrange
        await using var fake = await FakeUniFiConsole.StartAsync();
        using var other = TestCertificates.Create();
        var otherPin = CertificateInfo.Create(other).Pin;
        await using var test = TestConsole.ForFake(fake, otherPin);

        // Act
        await test.StartAsync();
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Console.PresentedPublicKeyPin is not null && test.Console.Status == ServiceStatus.Error,
            message: "The console should refuse the key.");

        // Assert
        Assert.Equal(fake.PublicKeyPin, test.Console.PresentedPublicKeyPin);
        Assert.Equal(CertificateInfo.Create(fake.Certificate).Fingerprint, test.Console.PresentedCertificateFingerprint);
        Assert.Equal(otherPin, test.Console.PublicKeyPin);
        Assert.Equal(
            "The UniFi console presented a certificate other than the trusted one. Check it and trust the new key by setting PublicKeyPin.",
            test.Console.StatusMessage);
    }

    [Fact]
    public async Task WhenTheCertificateChangesWhilePolling_ThenStatusIsErrorAndThePresentedKeyIsShown()
    {
        // Arrange
        await using var fake = await FakeUniFiConsole.StartAsync(closesConnections: true);
        var trustedPin = fake.PublicKeyPin;
        await using var test = TestConsole.ForFake(fake, trustedPin);
        await test.StartAsync();
        await test.WaitForPollAsync();
        await test.WaitForTimerAsync(1);
        using var original = fake.Certificate;
        fake.Certificate = TestCertificates.Create();

        // Act
        test.Time.Advance(PollingInterval);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Console.PresentedPublicKeyPin is not null && test.Console.Status == ServiceStatus.Error,
            message: "The console should refuse the new key.");
        Assert.Equal(fake.PublicKeyPin, test.Console.PresentedPublicKeyPin);
        Assert.NotEqual(trustedPin, test.Console.PresentedPublicKeyPin);
        Assert.Equal(trustedPin, test.Console.PublicKeyPin);
        Assert.False(test.Console.IsConnected);
        Assert.StartsWith("The UniFi console presented a certificate other than the trusted one.", test.Console.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenANewCertificateIsAcceptedWhileInError_ThenTheConsoleReconnectsAtOnce()
    {
        // Arrange
        await using var fake = await FakeUniFiConsole.StartAsync();
        using var other = TestCertificates.Create();
        await using var test = TestConsole.ForFake(fake, CertificateInfo.Create(other).Pin);
        await test.StartAsync();
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Console.PresentedPublicKeyPin is not null && test.Console.Status == ServiceStatus.Error,
            message: "The console should refuse the key.");

        // Act
        test.Console.PublicKeyPin = test.Console.PresentedPublicKeyPin;
        await test.Console.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await test.WaitForPollAsync();
        Assert.Equal(ServiceStatus.Running, test.Console.Status);
        Assert.Null(test.Console.PresentedPublicKeyPin);
    }

    [Fact]
    public async Task WhenSiteIsEmptyAndTheConsoleHasOneSite_ThenThatSiteIsPolled()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        await using var test = new TestConsole(_ => handler);

        // Act
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Assert
        Assert.Contains(handler.Requests, request => request.Path.EndsWith($"/v1/sites/{SiteId}/clients", StringComparison.Ordinal));
        Assert.Equal(SiteId.ToString(), test.Console.KnownClients.SiteId);
    }

    [Theory]
    [InlineData("site 02")]
    [InlineData("SECOND")]
    public async Task WhenSiteNamesASiteByNameOrInternalReference_ThenThatSiteIsPolled(string site)
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override("/sites", HttpStatusCode.OK, TwoSites);
        await using var test = new TestConsole(_ => handler);
        test.Console.Site = site;

        // Act
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Assert
        Assert.Contains(handler.Requests, request => request.Path.EndsWith($"/v1/sites/{OtherSiteId}/clients", StringComparison.Ordinal));
        Assert.DoesNotContain(handler.Requests, request => request.Path.Contains($"/v1/sites/{SiteId}/", StringComparison.Ordinal));
        Assert.Contains(handler.Requests, request => request.Path == "/proxy/network/api/s/second/stat/device");
        Assert.DoesNotContain(handler.Requests, request => request.Path.Contains("/api/s/default/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenSiteNamesAnUnknownSite_ThenStatusNamesTheAvailableSites()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        await using var test = new TestConsole(_ => handler);
        test.Console.Site = "Nowhere";

        // Act
        await test.StartAsync();

        // Assert
        await test.WaitForErrorAsync("Site 'Nowhere' not found. Sites: Site 01");
        Assert.DoesNotContain(handler.Requests, request => request.Path.Contains("/clients", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenSiteIsEmptyAndTheConsoleHasSeveralSites_ThenStatusAsksForOne()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override("/sites", HttpStatusCode.OK, TwoSites);
        await using var test = new TestConsole(_ => handler);

        // Act
        await test.StartAsync();

        // Assert
        await test.WaitForErrorAsync("The console has several sites. Set Site to one of: Site 01, Site 02");
    }

    [Fact]
    public async Task WhenTheApiKeyStaysRejected_ThenTheRetryDelayDoublesUpToTwoHours()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override("/info", HttpStatusCode.Unauthorized, UnauthorizedBody);
        await using var test = new TestConsole(_ => handler);
        await test.StartAsync();
        await test.WaitForTimerAsync(1);

        // Act
        for (var timer = 1; timer < 6; timer++)
        {
            test.Time.Advance(test.Time.DueTimes[^1]);
            await test.WaitForTimerAsync(timer + 1);
        }

        // Assert
        Assert.Equal(
            [TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(2), TimeSpan.FromHours(2)],
            test.Time.DueTimes);
        Assert.Equal(6, test.ConnectionCount);
        Assert.Equal(ServiceStatus.Error, test.Console.Status);
    }

    [Fact]
    public async Task WhenTheApiKeyIsEditedDuringThe401Backoff_ThenTheConsoleReconnectsAtOnce()
    {
        // Arrange
        await using var test = new TestConsole(options => options.ApiKey == ApiKey
            ? Fixtures.CreateHandler()
            : Fixtures.CreateHandler().Override("/info", HttpStatusCode.Unauthorized, UnauthorizedBody));
        test.Console.ApiKey = "revoked-key";
        await test.StartAsync();
        await test.WaitForErrorAsync(ApiKeyRejectedMessage);
        await test.WaitForTimerAsync(1);

        // Act
        test.Console.ApiKey = ApiKey;
        await test.Console.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await test.WaitForPollAsync();
        Assert.Equal(ServiceStatus.Running, test.Console.Status);
        Assert.Equal(2, test.ConnectionCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheHostAddressOrSiteChanges_ThenTheOldSubjectsAreCleared(bool isHostAddressChanged)
    {
        // Arrange
        const string otherHostAddress = "192.0.2.2";
        await using var test = new TestConsole(options => options.HostAddress == otherHostAddress
            ? Fixtures.CreateHandler().Override("/info", HttpStatusCode.Unauthorized, UnauthorizedBody)
            : Fixtures.CreateHandler()
                .Override("/sites", HttpStatusCode.OK, TwoSites)
                .Override($"/sites/{OtherSiteId}/clients", HttpStatusCode.Forbidden, """{"statusCode":403,"code":"api.forbidden","message":"Forbidden"}"""));
        test.Console.Site = "Site 01";
        await test.StartAsync();
        await test.WaitForPollAsync();
        Assert.NotEmpty(test.Console.Devices);
        Assert.NotEmpty(test.Console.Clients);
        Assert.NotEmpty(test.Console.Networks);
        Assert.NotEmpty(test.Console.WifiNetworks);

        // Act
        if (isHostAddressChanged)
        {
            test.Console.HostAddress = otherHostAddress;
        }
        else
        {
            test.Console.Site = "Site 02";
        }

        await test.Console.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await test.WaitForErrorAsync(isHostAddressChanged ? ApiKeyRejectedMessage : "The API key cannot read ");
        Assert.Empty(test.Console.Devices);
        Assert.Empty(test.Console.Clients);
        Assert.Empty(test.Console.Networks);
        Assert.Empty(test.Console.WifiNetworks);
        Assert.Null(test.Console.LastUpdated);
    }

    [Fact]
    public async Task WhenTheStoredSiteIdDiffersFromTheResolvedSite_ThenTheRestoredClientsAreDiscarded()
    {
        // Arrange
        var store = new TestKnownClientStore(new KnownClientFile(OtherSiteId, StoredClients()));
        await using var test = new TestConsole(_ => Fixtures.CreateHandler(), store);

        // Act
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Assert
        Assert.DoesNotContain(StoredClientMac, test.Console.Clients.Keys);
        Assert.DoesNotContain(OtherStoredClientMac, test.Console.Clients.Keys);
        var firstSave = store.Saved[0];
        Assert.Equal(SiteId.ToString(), firstSave.SiteId);
        Assert.Empty(firstSave.Clients);
        Assert.Equal(SiteId.ToString(), store.Saved[^1].SiteId);
    }

    [Fact]
    public async Task WhenTheConsoleRestarts_ThenStoredClientsAreRestoredWithUnknownPresence()
    {
        // Arrange
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new TestKnownClientStore(new KnownClientFile(SiteId.ToString(), StoredClients()));
        await using var test = new TestConsole(_ => new GatedHandler(gate.Task, Fixtures.CreateHandler()), store);

        try
        {
            // Act
            await test.StartAsync();
            await AsyncTestHelpers.WaitUntilAsync(() => test.Console.Clients.Count == 2, message: "The console should restore the stored clients.");

            // Assert
            Assert.Null(test.Console.Clients[StoredClientMac].IsPresent);
            Assert.Null(test.Console.Clients[OtherStoredClientMac].IsPresent);
            Assert.Equal("Phone", test.Console.Clients[StoredClientMac].Name);
            Assert.Null(test.Console.LastUpdated);
        }
        finally
        {
            gate.TrySetResult();
        }
    }

    [Fact]
    public async Task WhenTheConsoleStops_ThenTheKnownClientsAreSavedAfterTheLastPoll()
    {
        // Arrange
        var store = new TestKnownClientStore(new KnownClientFile(null, []));
        await using var test = new TestConsole(_ => Fixtures.CreateHandler(), store);
        await test.StartAsync();
        await test.WaitForPollAsync();
        var savesBeforeStop = store.Saved.Count;

        // Act
        await test.DisposeAsync();

        // Assert
        Assert.Equal(savesBeforeStop + 1, store.Saved.Count);
        Assert.Equal(test.Console.Clients.Count, store.Saved[^1].Clients.Count);
        Assert.Equal(ServiceStatus.Stopped, test.Console.Status);
    }

    [Fact]
    public async Task WhenTheKnownClientFileIsCorrupt_ThenAWarningIsLoggedAndTheConsoleStartsEmpty()
    {
        // Arrange
        var logger = new RecordingLogger<UniFiConsole>();
        var store = new TestKnownClientStore(new KnownClientFile(null, [])) { IsCorrupt = true };
        await using var test = new TestConsole(_ => Fixtures.CreateHandler(), store, logger);

        // Act
        await test.StartAsync();
        await test.WaitForPollAsync();

        // Assert
        Assert.Single(logger.Warnings, warning => warning.Contains("unreadable or corrupt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheConsoleHasADataFolder_ThenTheKnownClientsAreKeptInIt()
    {
        // Arrange
        var dataDirectory = CreateDataDirectoryPath();
        var test = new TestConsole(_ => Fixtures.CreateHandler());
        try
        {
            Attach(CreateContext(new FakePathResolver(), new TestSubjectDataDirectories(dataDirectory)), test.Console);
            var expectedFile = Path.Combine(TestSubjectDataDirectories.GetDirectory(dataDirectory), "known-clients.json");

            // Act
            await test.StartAsync();
            await test.WaitForPollAsync();

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => File.Exists(expectedFile), message: "The console should save its known clients.");
            await test.DisposeAsync();
            Assert.Equal([expectedFile], Directory.GetFiles(dataDirectory, "*", SearchOption.AllDirectories));
        }
        finally
        {
            await test.DisposeAsync();
            DeleteDirectory(dataDirectory);
        }
    }

    [Fact]
    public async Task WhenTheConsoleStartsAgain_ThenItRequestsItsDataFolderAgain()
    {
        // Arrange
        var dataDirectory = CreateDataDirectoryPath();
        var directories = new TestSubjectDataDirectories(dataDirectory);
        var test = new TestConsole(_ => Fixtures.CreateHandler());
        try
        {
            Attach(CreateContext(new FakePathResolver(), directories), test.Console);
            await test.StartAsync();
            await test.WaitForPollAsync();
            await test.Console.StopAsync(CancellationToken.None);
            var requestsOfTheFirstRun = directories.RequestCount;

            // Act
            await test.StartAsync();
            await AsyncTestHelpers.WaitUntilAsync(() => directories.RequestCount > requestsOfTheFirstRun, message: "The console should request its data folder again.");

            // Assert
            Assert.Equal(1, requestsOfTheFirstRun);
        }
        finally
        {
            await test.DisposeAsync();
            DeleteDirectory(dataDirectory);
        }
    }

    [Fact]
    public async Task WhenTheConsoleHasNoDataFolder_ThenTheKnownClientsAreNotKept()
    {
        // Arrange
        var logger = new RecordingLogger<UniFiConsole>();
        await using var test = new TestConsole(_ => Fixtures.CreateHandler(), logger: logger);
        Attach(CreateContext(new FakePathResolver()), test.Console);

        // Act
        await test.StartAsync();
        await test.WaitForTimerAsync(1);

        // Assert
        Assert.Null(test.Console.KnownClientStore);
        Assert.NotEmpty(test.Console.Clients);
        Assert.Empty(logger.Warnings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheConsoleGetsADataFolderAfterStarting_ThenTheKnownClientsAreLoadedAndSaved(bool isFileOfTheSite)
    {
        // Arrange
        var dataDirectory = CreateDataDirectoryPath();
        var expectedFile = Path.Combine(TestSubjectDataDirectories.GetDirectory(dataDirectory), "known-clients.json");
        new UniFiKnownClientStore(expectedFile).Save(new KnownClientFile(isFileOfTheSite ? SiteId.ToString() : OtherSiteId, StoredClients()));
        var test = new TestConsole(_ => Fixtures.CreateHandler());
        try
        {
            await test.StartAsync();
            await test.WaitForTimerAsync(1);
            Assert.DoesNotContain(StoredClientMac, test.Console.Clients.Keys);
            Assert.Null(test.Console.KnownClientStore);

            // Act
            Attach(CreateContext(new FakePathResolver(), new TestSubjectDataDirectories(dataDirectory)), test.Console);
            test.Time.Advance(PollingInterval);
            await test.WaitForTimerAsync(2);

            // Assert
            Assert.NotNull(test.Console.KnownClientStore);
            Assert.Equal(isFileOfTheSite, test.Console.Clients.ContainsKey(StoredClientMac));
            if (isFileOfTheSite)
            {
                Assert.False(test.Console.Clients[StoredClientMac].IsPresent);
            }

            var saved = new UniFiKnownClientStore(expectedFile).Load(out var isCorrupt);
            Assert.False(isCorrupt);
            Assert.Equal(SiteId.ToString(), saved.SiteId);
            Assert.Equal(test.Console.Clients.Count, saved.Clients.Count);
            Assert.Equal(isFileOfTheSite, saved.Clients.Any(client => client.MacAddress == StoredClientMac));
        }
        finally
        {
            await test.DisposeAsync();
            DeleteDirectory(dataDirectory);
        }
    }

    [Fact]
    public async Task WhenTheDataFolderCannotBeGotten_ThenOneWarningIsLoggedAndALaterPollTriesAgain()
    {
        // Arrange
        var dataDirectory = CreateDataDirectoryPath();
        var directories = new TestSubjectDataDirectories(dataDirectory) { Failure = new IOException("Disk full.") };
        var logger = new RecordingLogger<UniFiConsole>();
        var test = new TestConsole(_ => Fixtures.CreateHandler(), logger: logger);
        try
        {
            Attach(CreateContext(new FakePathResolver(), directories), test.Console);
            await test.StartAsync();
            await test.WaitForTimerAsync(1);
            Assert.Equal(1, directories.RequestCount);
            Assert.Null(test.Console.KnownClientStore);

            // Act
            directories.Failure = null;
            test.Time.Advance(PollingInterval);
            await test.WaitForTimerAsync(2);

            // Assert
            Assert.NotNull(test.Console.KnownClientStore);
            Assert.Single(logger.Warnings, warning => warning.Contains("data folder", StringComparison.Ordinal));
        }
        finally
        {
            await test.DisposeAsync();
            DeleteDirectory(dataDirectory);
        }
    }

    [Theory]
    [InlineData(null, ApiKey)]
    [InlineData(HostAddress, null)]
    [InlineData(HostAddress, "rejected-api-key")]
    public async Task WhenAConsoleWithoutADataFolderCannotPoll_ThenNoDataFolderIsRequested(string? hostAddress, string? apiKey)
    {
        // Arrange
        var dataDirectory = CreateDataDirectoryPath();
        var directories = new TestSubjectDataDirectories(dataDirectory);
        await using var test = new TestConsole(_ => Fixtures.CreateHandler()
            .Override("/info", HttpStatusCode.Unauthorized, UnauthorizedBody));
        test.Console.HostAddress = hostAddress;
        test.Console.ApiKey = apiKey;
        Attach(CreateContext(new FakePathResolver(), directories), test.Console);

        // Act
        await test.StartAsync();
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Console.StatusMessage is not (null or "Connecting..."),
            message: "The console should report why it does not poll.");

        // Assert
        Assert.Equal(0, directories.RequestCount);
        Assert.Null(test.Console.DataDirectoryId);
    }

    [Fact]
    public async Task WhenAnUnconfiguredConsoleHasADataFolder_ThenTheStoredClientsAreRestored()
    {
        // Arrange
        var dataDirectory = CreateDataDirectoryPath();
        var expectedFile = Path.Combine(TestSubjectDataDirectories.GetDirectory(dataDirectory), "known-clients.json");
        new UniFiKnownClientStore(expectedFile).Save(new KnownClientFile(SiteId.ToString(), StoredClients()));
        var test = new TestConsole(_ => Fixtures.CreateHandler());
        try
        {
            test.Console.HostAddress = null;
            test.Console.DataDirectoryId = TestSubjectDataDirectories.DataDirectoryId;
            Attach(CreateContext(new FakePathResolver(), new TestSubjectDataDirectories(dataDirectory)), test.Console);

            // Act
            await test.StartAsync();

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => test.Console.Clients.Count == 2, message: "The console should restore the stored clients.");
        }
        finally
        {
            await test.DisposeAsync();
            DeleteDirectory(dataDirectory);
        }
    }

    [Fact]
    public async Task WhenADeviceHasNoMacAddress_ThenTheStatusMessageNamesTheDevice()
    {
        // Arrange
        var overviews = System.Text.Json.Nodes.JsonNode.Parse(Fixtures.Read("devices.json"))!;
        var device = overviews["data"]!.AsArray()[0]!.AsObject();
        device.Remove("macAddress");
        var deviceId = device["id"]!.GetValue<string>();
        var handler = Fixtures.CreateHandler().Override($"/sites/{SiteId}/devices", HttpStatusCode.OK, overviews.ToJsonString());
        await using var test = new TestConsole(_ => handler);

        // Act
        await test.StartAsync();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => test.Console.StatusMessage?.StartsWith("Data may be stale (1 of 3)", StringComparison.Ordinal) == true,
            message: "The console should report the failed poll.");
        Assert.Equal(
            $"Data may be stale (1 of 3): The console returned data HomeBlaze cannot read for devices: The device '{deviceId}' has no valid MAC address.",
            test.Console.StatusMessage);
    }

    [Fact]
    public async Task WhenADeviceSubjectReportsTheMacAddressOfAClient_ThenTheClientLinksToItAfterThePoll()
    {
        // Arrange
        var resolver = new FakePathResolver();
        var context = CreateContext(resolver);
        await using var test = new TestConsole(_ => Fixtures.CreateHandler());
        Attach(context, test.Console);
        await test.StartAsync();
        await test.WaitForTimerAsync(1);
        var client = test.Console.Clients.Values.First(candidate => candidate.IsPresent == true);
        var device = new TestNetworkDevice(client.MacAddress);
        resolver.Paths[device] = "/Devices/Device.json";
        Attach(context, device);

        // Act
        test.Time.Advance(PollingInterval);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => client.DevicePath == "/Devices/Device.json", message: "The client should link to the device.");
    }

    private static KnownClient[] StoredClients() =>
    [
        new(StoredClientMac, "Phone", new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)),
        new(OtherStoredClientMac, null, new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero))
    ];

    private static string CreateDataDirectoryPath() =>
        Path.Combine(Path.GetTempPath(), "unifi-loop-tests-" + Guid.NewGuid().ToString("N"));

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, true);
        }
    }

    private static IInterceptorSubjectContext CreateContext(ISubjectPathResolver resolver, ISubjectDataDirectoryProvider? dataDirectories = null)
    {
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        context.AddService(resolver);
        if (dataDirectories is not null)
        {
            context.AddService(dataDirectories);
        }

        return context;
    }

    private static void Attach(IInterceptorSubjectContext context, IInterceptorSubject subject) =>
        subject.Context.AddFallbackContext(context);

    private sealed class TestConsole : IAsyncDisposable
    {
        private int _connectionCount;
        private bool _isDisposed;

        internal TestConsole(Func<UniFiConnectionOptions, HttpMessageHandler>? createHandler, IUniFiKnownClientStore? store = null, ILogger<UniFiConsole>? logger = null)
        {
            Console = new UniFiConsole(logger ?? NullLogger<UniFiConsole>.Instance)
            {
                HostAddress = HostAddress,
                ApiKey = ApiKey,
                PollingInterval = PollingInterval,
                RetryInterval = RetryInterval,
                TimeProvider = Time,
                KnownClientStore = store
            };

            if (createHandler is not null)
            {
                Console.ConnectionFactory = options =>
                {
                    Interlocked.Increment(ref _connectionCount);
                    return new UniFiConnection(createHandler(options), options.HostAddress, options.ApiKey, NullLogger.Instance);
                };
            }
        }

        internal UniFiConsole Console { get; }

        internal CountingTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

        internal int ConnectionCount => Volatile.Read(ref _connectionCount);

        /// <summary>A console that connects to the fake over TLS.</summary>
        internal static TestConsole ForFake(FakeUniFiConsole fake, string? publicKeyPin)
        {
            var test = new TestConsole(null);
            test.Console.HostAddress = fake.HostAddress;
            test.Console.ApiKey = FakeUniFiConsole.ApiKey;
            test.Console.PublicKeyPin = publicKeyPin;
            return test;
        }

        internal Task StartAsync() => Console.StartAsync(CancellationToken.None);

        internal Task WaitForPollAsync() =>
            AsyncTestHelpers.WaitUntilAsync(
                () => Console.IsConnected && Console.LastUpdated is not null,
                message: "The console should connect and poll.");

        /// <summary>Waits until the loop waits on its <paramref name="count"/>th timer, so that advancing the time fires it.</summary>
        internal Task WaitForTimerAsync(int count) =>
            AsyncTestHelpers.WaitUntilAsync(() => Time.TimerCount == count, message: $"The console should wait on timer {count}.");

        /// <summary>Waits for the error status with a message starting with <paramref name="message"/>; the message is written after the status.</summary>
        internal Task WaitForErrorAsync(string message) =>
            AsyncTestHelpers.WaitUntilAsync(
                () => Console.Status == ServiceStatus.Error && Console.StatusMessage?.StartsWith(message, StringComparison.Ordinal) == true,
                () => $"The console should report an error starting with '{message}', not '{Console.StatusMessage}'.");

        public async ValueTask DisposeAsync()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            await Console.StopAsync(CancellationToken.None);
            Console.Dispose();
        }
    }

    private sealed class GatedHandler(Task gate, HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await gate.WaitAsync(cancellationToken);
            return await base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class FakePathResolver : ISubjectPathResolver
    {
        internal ConcurrentDictionary<IInterceptorSubject, string> Paths { get; } = new();

        public string? GetPath(IInterceptorSubject subject, PathStyle style) => Paths.GetValueOrDefault(subject);

        public IReadOnlyList<string> GetPaths(IInterceptorSubject subject, PathStyle style) =>
            GetPath(subject, style) is { } path ? [path] : [];

        public IInterceptorSubject? ResolveSubject(string path, PathStyle style, IInterceptorSubject? relativeTo = null) => null;
    }
}
