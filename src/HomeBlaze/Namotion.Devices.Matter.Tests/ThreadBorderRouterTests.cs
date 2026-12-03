using HomeBlaze.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.Matter.Tests;

public class ThreadBorderRouterTests
{
    private const string Put = "PUT /node/dataset/active";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenThereIsNoNetwork_ThenItIsCreatedStartedAndPassedToTheServer(bool useUnixSocket)
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync(useUnixSocket);

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader);

        // Assert
        Assert.Equal(router.Dataset, Assert.Single(session.SentDatasets));
        Assert.Matches("^HomeBlaze-[0-9A-F]{4}$", session.Controller.ThreadNetworkName);
        Assert.Equal(router.Firmware, session.Controller.ThreadFirmware);
        Assert.Null(session.Controller.ThreadProblem);
    }

    [Fact]
    public async Task WhenThereIsANetwork_ThenItIsPassedToTheServerAndNothingIsWritten()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "router";

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Router);
        await AsyncTestHelpers.WaitUntilAsync(() => session.SentDatasets.Count > 0);

        // Assert
        Assert.Equal(router.Dataset, Assert.Single(session.SentDatasets));
        Assert.Equal("Existing", session.Controller.ThreadNetworkName);
        Assert.DoesNotContain(ReadRequests(router), request => request.StartsWith("PUT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheServerHasTheNetwork_ThenLaterChecksDoNotSendItAgain()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.IsThreadDatasetSet == true && session.SentDatasets.Count == 1);

        // Act: two checks that show a changed firmware
        foreach (var firmware in (string[])["first", "second"])
        {
            router.Firmware = firmware;
            await session.CheckUntilAsync(() => session.Controller.ThreadFirmware == firmware);
        }

        // Assert
        Assert.Single(session.SentDatasets);
    }

    [Fact]
    public async Task WhenOnlyTheKeysOfTheNetworkChange_ThenTheNewDatasetIsSent()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing", "1122334455667788");
        router.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.SentDatasets.Count == 1);

        // Act
        var changed = FakeThreadBorderRouter.CreateDataset("Existing", "1122334455667788");
        router.Dataset = changed;
        await session.CheckUntilAsync(() => session.SentDatasets.Count > 1);

        // Assert
        Assert.Equal(changed, session.SentDatasets[^1]);
    }

    [Fact]
    public async Task WhenTheServerReconnects_ThenTheDatasetIsSentAgain()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.SentDatasets.Count == 1);

        // Act: applying the configuration connects again
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => session.SentDatasets.Count > 1);

        // Assert
        Assert.All(session.SentDatasets, dataset => Assert.Equal(router.Dataset, dataset));
    }

    [Theory]
    [InlineData(true, null, null)]
    [InlineData(false, "1122334455667788", null)]
    [InlineData(false, null, "Other")]
    [InlineData(false, null, "homeblaze-thread-1122334455667788")]
    public async Task WhenTheServerHasAnyNetworkButTheBorderRouterHasNone_ThenNoneIsCreated(bool isDefaultSet, string? extendedPanId, string? namedEntryId)
    {
        // Arrange: the server information says so, the default entry already has a network, or only a named entry exists
        await using var router = await FakeThreadBorderRouter.StartAsync();
        await using var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.Server.ServerInfo!["thread_credentials_set"] = isDefaultSet;
        session.ServerExtendedPanId = extendedPanId;
        session.NamedEntryId = namedEntryId;

        // Act
        await session.StartControllerAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null || router.Dataset is not null);

        // Assert
        Assert.True(router.Dataset is null, "A network was created.");
        Assert.Contains("no new network was created", session.Controller.ThreadProblem, StringComparison.Ordinal);
        Assert.Empty(session.SentDatasets);
    }

    [Fact]
    public async Task WhenTheServersNetworksCannotBeRead_ThenNoneIsCreatedAndTheProblemIsShown()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        await using var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.HasCredentialsError = true;

        // Act
        await session.StartControllerAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null || router.Dataset is not null);

        // Assert
        Assert.True(router.Dataset is null, "A network was created.");
        Assert.Contains("(MatterException), so no new network was created", session.Controller.ThreadProblem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAnotherControllerCreatesTheNetworkFirst_ThenItsNetworkIsKeptAndUsed()
    {
        // Arrange: the other controller's network appears between the check and the write, which answers 412
        await using var router = await FakeThreadBorderRouter.StartAsync();
        var other = FakeThreadBorderRouter.CreateDataset("Other");
        router.Override = context =>
        {
            if ($"{context.Request.Method} {context.Request.Path}" == Put)
            {
                router.Dataset = other;
            }

            return Task.FromResult(false);
        };

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.SentDatasets.Count > 0);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null);

        // Assert: it is not turned on either, because the other controller does that
        Assert.Equal(other, router.Dataset);
        Assert.All(session.SentDatasets, dataset => Assert.Equal(other, dataset));
        Assert.Equal("disabled", router.State);
        Assert.Contains("turned off", session.Controller.ThreadProblem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTwoControllersStartTogether_ThenBothUseTheSameNetwork()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        await using var first = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        await using var second = await ThreadBorderRouterTestSession.CreateAsync(router.Url);

        // Act
        await Task.WhenAll(first.StartControllerAsync(), second.StartControllerAsync());
        await first.CheckUntilAsync(() => first.Controller.ThreadState == ThreadBorderRouterState.Leader && first.SentDatasets.Count > 0);
        await second.CheckUntilAsync(() => second.Controller.ThreadState == ThreadBorderRouterState.Leader && second.SentDatasets.Count > 0);

        // Assert
        Assert.All(first.SentDatasets.Concat(second.SentDatasets), dataset => Assert.Equal(router.Dataset, dataset));
    }

    [Fact]
    public async Task WhenThreadIsOnWithoutANetwork_ThenTheConflictIsShown()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.State = "detached";

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState is not null);

        // Assert
        Assert.Equal(ThreadBorderRouterState.Detached, session.Controller.ThreadState);
        Assert.Contains("Thread is turned on without one", session.Controller.ThreadProblem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheAnswerToTheCreationIsLost_ThenTheCreatedNetworkIsStillTurnedOn()
    {
        // Arrange: the network is created, but the request fails
        await using var router = await FakeThreadBorderRouter.StartAsync();
        var isFirst = true;
        router.Override = async context =>
        {
            if ($"{context.Request.Method} {context.Request.Path}" != Put || !isFirst)
            {
                return false;
            }

            isFirst = false;
            var body = await System.Text.Json.Nodes.JsonNode.ParseAsync(context.Request.Body);
            router.Dataset = FakeThreadBorderRouter.CreateDataset(body!["networkName"]!.GetValue<string>());
            context.Abort();
            return true;
        };

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await session.CheckUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader);

        // Assert
        Assert.Single(ReadRequests(router), request => request == Put);
        Assert.Null(session.Controller.ThreadProblem);
    }

    [Fact]
    public async Task WhenTheCreationIsRepeatedAndAnsweredWith412_ThenTheCreatedNetworkIsStillTurnedOn()
    {
        // Arrange: the border router gets the request twice, and the second answer arrives
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Override = async context =>
        {
            if ($"{context.Request.Method} {context.Request.Path}" != Put)
            {
                return false;
            }

            var body = await System.Text.Json.Nodes.JsonNode.ParseAsync(context.Request.Body);
            router.Dataset ??= FakeThreadBorderRouter.CreateDataset(body!["networkName"]!.GetValue<string>());
            context.Response.StatusCode = StatusCodes.Status412PreconditionFailed;
            return true;
        };

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader || session.Controller.ThreadProblem is not null);

        // Assert
        Assert.Null(session.Controller.ThreadProblem);
        Assert.Equal("leader", router.State);
    }

    [Fact]
    public async Task WhenAnExistingNetworkIsTurnedOff_ThenItStaysOffAndThePageSaysSo()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null);

        // Assert
        Assert.Contains("turned off", session.Controller.ThreadProblem, StringComparison.Ordinal);
        Assert.Equal("disabled", router.State);
    }

    [Theory]
    [InlineData("/node/state", 500, "status 500")]
    [InlineData("/node/dataset/active", 503, "status 503")]
    public async Task WhenTheBorderRouterAnswersWithAnError_ThenTheStatusIsShown(string path, int status, string expected)
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        router.Override = context =>
        {
            context.Response.StatusCode = status;
            return Task.FromResult(context.Request.Path == path);
        };

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null);

        // Assert
        Assert.Contains(expected, session.Controller.ThreadProblem, StringComparison.Ordinal);
        Assert.Null(session.Controller.ThreadState);
    }

    [Theory]
    [InlineData("/node/state", "leader")]
    [InlineData("/node/state", "\"unknown\"")]
    [InlineData("/node/state", "1")]
    [InlineData("/node/dataset/active", "0e08")]
    public async Task WhenAnAnswerIsNotValid_ThenThePathIsShownWithoutTheAnswer(string path, string answer)
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        router.Override = async context =>
        {
            if (context.Request.Path != path)
            {
                return false;
            }

            await context.Response.WriteAsync(answer);
            return true;
        };

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null);

        // Assert
        Assert.Equal($"The Thread border router's answer to {path} is not valid.", session.Controller.ThreadProblem);
    }

    [Fact]
    public async Task WhenTheFirmwareVersionFails_ThenTheDatasetIsStillSentAndTheErrorShown()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        router.Override = context =>
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return Task.FromResult(context.Request.Path == "/node/coprocessor/version");
        };

        // Act: the second check has the connection
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await session.WaitForIdleChecksAsync();

        // Assert
        Assert.Equal(router.Dataset, Assert.Single(session.SentDatasets));
        Assert.Equal(ThreadBorderRouterState.Leader, session.Controller.ThreadState);
        Assert.Null(session.Controller.ThreadFirmware);
        Assert.Contains("status 500", session.Controller.ThreadProblem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheFirmwareVersionIsNotSupported_ThenEverythingElseWorks()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        router.Override = context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.FromResult(context.Request.Path == "/node/coprocessor/version");
        };

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader);

        // Assert
        Assert.Null(session.Controller.ThreadFirmware);
        Assert.Null(session.Controller.ThreadProblem);
    }

    [Theory]
    [InlineData("unix:///tmp/no-such-border-router.sock", "does not exist")]
    [InlineData("http://127.0.0.1:1", "refused")]
    public async Task WhenTheBorderRouterIsUnreachable_ThenTheHintNamesTheFirmwareWithoutClaimingToKnow(string url, string reason)
    {
        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null);

        // Assert
        Assert.Contains(reason, session.Controller.ThreadProblem, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Thread firmware (OpenThread RCP), which HomeBlaze cannot check itself", session.Controller.ThreadProblem, StringComparison.Ordinal);
        Assert.Null(session.Controller.ThreadState);
        Assert.True(session.Controller.IsConnected);
    }

    [Fact]
    public async Task WhenTheBorderRouterDoesNotAnswer_ThenTheCheckTimesOutAndALaterOneWorks()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        router.Override = async context =>
        {
            await Task.Delay(Timeout.Infinite, context.RequestAborted).ContinueWith(_ => { }, TaskScheduler.Default);
            return true;
        };
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await router.Requests.Reader.ReadAsync();

        // Act
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            session.Time.Advance(ThreadBorderRouterConnection.RequestTimeout);
            return session.Controller.ThreadProblem is not null;
        });
        var problem = session.Controller.ThreadProblem;
        router.Override = null;
        await session.CheckUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader);

        // Assert
        Assert.Contains("no answer within 10 seconds", problem, StringComparison.Ordinal);
        Assert.Null(session.Controller.ThreadProblem);
        Assert.Single(session.Logger.Entries, entry => entry.Text.Contains("no answer within", StringComparison.Ordinal));
        Assert.Contains(session.Logger.Entries, entry => entry.Text.Contains("works again", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheBorderRouterRedirects_ThenItIsNotFollowed()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.Override = context =>
        {
            context.Response.Redirect("/elsewhere");
            return Task.FromResult(true);
        };

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null);

        // Assert
        Assert.Contains("status 302", session.Controller.ThreadProblem, StringComparison.Ordinal);
        Assert.DoesNotContain("GET /elsewhere", ReadRequests(router));
    }

    [Fact]
    public async Task WhenTheUrlIsRemoved_ThenTheStatusIsClearedAndADatasetCanBeSetByHand()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader);
        var manual = FakeThreadBorderRouter.CreateDataset("Manual");
        var rejection = await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.Controller.SetThreadDatasetAsync(manual, CancellationToken.None));

        // Act
        session.Controller.ThreadBorderRouterUrl = null;
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller is { ThreadState: null, ThreadNetworkName: null });
        await session.Server.ReadRequestAsync("start_listening");
        await session.Server.ReadRequestAsync("start_listening"); // the new connection
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.Status == HomeBlaze.Abstractions.ServiceStatus.Running);
        await session.Controller.SetThreadDatasetAsync(manual, CancellationToken.None);

        // Assert
        Assert.Contains("comes from the border router", rejection.Message, StringComparison.Ordinal);
        Assert.Equal(manual, session.SentDatasets[^1]);
    }

    [Fact]
    public async Task WhenTheUrlIsNotValid_ThenItIsShownAndNotRepeated()
    {
        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync("http://name:password@127.0.0.1:8081");
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null);

        // Assert
        Assert.Contains("is not valid", session.Controller.ThreadProblem, StringComparison.Ordinal);
        Assert.DoesNotContain("password", session.Controller.ThreadProblem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenEverythingFails_ThenNoKeyReachesTheLogTheStateOrTheConfiguration()
    {
        // Arrange: the server quotes the dataset in its error, and the border router then answers with a damaged one
        await using var router = await FakeThreadBorderRouter.StartAsync();
        var dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.Dataset = dataset;
        router.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.SetDatasetError = "Invalid dataset";
        var problems = new List<string?>();

        // Act
        await session.StartControllerAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null);
        problems.Add(session.Controller.ThreadProblem);
        router.Dataset = dataset + "0";
        await session.CheckUntilAsync(() => session.Controller.ThreadProblem?.Contains("is not valid", StringComparison.Ordinal) == true);
        problems.Add(session.Controller.ThreadProblem);
        var configuration = Serialize(session.Controller);

        // Assert: the values of the key and the PSKc, as hex in either case
        var key = dataset[^32..];
        var pskc = dataset[^68..^36];
        var texts = session.Logger.Entries.Select(entry => entry.Text)
            .Concat(problems.OfType<string>())
            .Concat(session.Controller.TryGetRegisteredSubject()!.Properties.Select(property => property.GetValue()?.ToString() ?? ""))
            .Append(configuration)
            .ToArray();
        Assert.Contains(router.Url, configuration, StringComparison.Ordinal);
        Assert.Contains("could not be passed to the Matter server (MatterException)", problems[0], StringComparison.Ordinal);
        Assert.Contains(session.Logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.All(texts, text =>
        {
            Assert.DoesNotContain(key, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(pskc, text, StringComparison.OrdinalIgnoreCase);
        });
    }

    /// <summary>Gets the configuration as HomeBlaze writes it to the file.</summary>
    private static string Serialize(MatterController controller)
    {
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(MatterController)]);
        using var services = new ServiceCollection().BuildServiceProvider();
        return new ConfigurableSubjectSerializer(typeProvider, services).Serialize(controller);
    }

    private static List<string> ReadRequests(FakeThreadBorderRouter router)
    {
        var requests = new List<string>();
        while (router.Requests.Reader.TryRead(out var request))
        {
            requests.Add(request);
        }

        return requests;
    }
}
