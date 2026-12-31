using Namotion.Interceptor.Testing;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.ThreadNetwork;

/// <summary>
/// HomeBlaze keeps the border router's dataset in its own named entry of the Matter server, one per network, and
/// commissions with it. It never writes the default entry or an entry of another client.
/// </summary>
public class ThreadDatasetEntryTests
{
    private const string ExtendedPanId = "1122334455667788";
    private const string EntryId = "homeblaze-thread-1122334455667788";
    private const string QrCode = "MT:Y.K90AFN00A90648G00";

    [Fact]
    public async Task WhenTheDatasetIsPassedOn_ThenOnlyHomeBlazesEntryOfThatNetworkIsWritten()
    {
        // Arrange: the server has a network in its default entry and in an entry of another client
        await using var router = await StartRouterAsync(ExtendedPanId);
        await using var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.Server.ServerInfo!["thread_credentials_set"] = true;
        session.ServerExtendedPanId = "AAAAAAAAAAAAAAAA";
        session.ChangeNamedEntry("Other", "BBBBBBBBBBBBBBBB");

        // Act
        await session.StartControllerAsync();
        await session.WaitForIdleChecksAsync();

        // Assert
        Assert.Equal([EntryId], session.WrittenEntryIds);
        Assert.DoesNotContain(session.CredentialCommands, command => command.StartsWith("remove", StringComparison.Ordinal));
        Assert.Equal("AAAAAAAAAAAAAAAA", session.ServerExtendedPanId);
        Assert.Equal(EntryId, session.Controller.GetThreadEntryId());
        Assert.True(session.Controller.IsThreadDatasetSet);
    }

    [Fact]
    public async Task WhenTheBorderRouterHasAnotherNetwork_ThenItGetsItsOwnEntryAndTheFirstOneStays()
    {
        // Arrange
        await using var router = await StartRouterAsync(ExtendedPanId);
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.SentDatasets.Count == 1);

        // Act
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Second", "CCCCCCCCCCCCCCCC");
        await session.CheckUntilAsync(() => session.SentDatasets.Count == 2);

        // Assert
        Assert.Equal([EntryId, "homeblaze-thread-cccccccccccccccc"], session.WrittenEntryIds);
        Assert.Equal("homeblaze-thread-cccccccccccccccc", session.Controller.GetThreadEntryId());
    }

    [Theory]
    [InlineData("DDDDDDDDDDDDDDDD")]
    [InlineData(null)]
    public async Task WhenAnotherClientChangesOrRemovesHomeBlazesEntry_ThenItIsWrittenAgain(string? extendedPanId)
    {
        // Arrange
        await using var router = await StartRouterAsync(ExtendedPanId);
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.SentDatasets.Count == 1);

        // Act: another network in the entry, or no entry
        if (extendedPanId is null)
        {
            session.RemoveNamedEntry(EntryId);
        }
        else
        {
            session.ChangeNamedEntry(EntryId, extendedPanId);
        }

        await session.CheckUntilAsync(() => session.SentDatasets.Count > 1);

        // Assert
        Assert.All(session.WrittenEntryIds, id => Assert.Equal(EntryId, id));
        Assert.Equal(router.Dataset, session.SentDatasets[^1]);
    }

    [Fact]
    public async Task WhenABorderRouterIsConfigured_ThenCommissioningNamesHomeBlazesEntry()
    {
        // Arrange
        await using var router = await StartRouterAsync(ExtendedPanId);
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.GetThreadEntryId() == EntryId);

        // Act
        await session.Controller.CommissionAsync(QrCode, networkOnly: false, CancellationToken.None);

        // Assert
        var request = await session.Server.ReadRequestAsync("commission_with_code");
        Assert.Equal(EntryId, request["args"]!["thread_dataset_id"]!.GetValue<string>());
    }

    [Fact]
    public async Task WhenAnotherClientRemovedTheEntryBeforeCommissioning_ThenTheMessageSaysSoAndTheEntryIsWrittenAgain()
    {
        // Arrange
        await using var router = await StartRouterAsync(ExtendedPanId);
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.GetThreadEntryId() == EntryId);
        session.RemoveNamedEntry(EntryId);

        // Act
        var refused = await Record.ExceptionAsync(() => session.Controller.CommissionAsync(QrCode, networkOnly: false, CancellationToken.None));

        // Assert: the check that the refusal asks for writes the entry again, without waiting for the interval
        Assert.Contains("no longer on the Matter server", Assert.IsType<InvalidOperationException>(refused).Message, StringComparison.Ordinal);
        await AsyncTestHelpers.WaitUntilAsync(() => session.SentDatasets.Count == 2);
    }

    [Fact]
    public async Task WhenNoBorderRouterIsConfigured_ThenCommissioningNamesNoEntry()
    {
        // Arrange
        await using var session = await ThreadBorderRouterTestSession.StartAsync(null);

        // Act
        await session.Controller.CommissionAsync(QrCode, networkOnly: false, CancellationToken.None);

        // Assert
        var request = await session.Server.ReadRequestAsync("commission_with_code");
        Assert.False(request["args"]!.AsObject().ContainsKey("thread_dataset_id"));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(null)]
    public async Task WhenTheEntryIsNotKnownYet_ThenACodeThatNamesTheNetworkOrNothingIsAddedOnTheNetwork(int? capabilities)
    {
        // Arrange: the border router only answers with errors, and the server could commission over Bluetooth
        await using var session = await StartWithoutEntryAsync(capabilities, isDefaultSet: true);

        // Act
        var plan = await session.Controller.PlanCommissioningAsync(QrCode, CancellationToken.None);
        await session.Controller.CommissionDeviceAsync(QrCode, CancellationToken.None);

        // Assert
        Assert.True(plan.NetworkOnly);
        Assert.Null(plan.Problem);
        var request = await session.Server.ReadRequestAsync("commission_with_code");
        Assert.True(request["args"]!["network_only"]!.GetValue<bool>());
        Assert.False(request["args"]!.AsObject().ContainsKey("thread_dataset_id"));
    }

    [Fact]
    public async Task WhenTheEntryIsNotKnownYetAndTheServerHasADefaultDataset_ThenABluetoothOnlyCodeIsRefusedWithTheBorderRoutersProblem()
    {
        // Arrange: a Thread device would join the network of the default entry
        await using var session = await StartWithoutEntryAsync(capabilities: 2, isDefaultSet: true);

        // Act
        var plan = await session.Controller.PlanCommissioningAsync(QrCode, CancellationToken.None);
        var refused = await Record.ExceptionAsync(() => session.Controller.CommissionDeviceAsync(QrCode, CancellationToken.None));
        var refusedDirectly = await Record.ExceptionAsync(() => session.Controller.CommissionAsync(QrCode, networkOnly: false, CancellationToken.None));
        await session.Controller.CommissionAsync(QrCode, networkOnly: true, CancellationToken.None);

        // Assert: the problem names why the border router's network is missing; nothing was sent before the last request
        Assert.NotNull(session.Controller.ThreadProblem);
        Assert.Contains(session.Controller.ThreadProblem, plan.Problem, StringComparison.Ordinal);
        Assert.Equal(plan.Problem, Assert.IsType<InvalidOperationException>(refused).Message);
        Assert.Equal(plan.Problem, Assert.IsType<InvalidOperationException>(refusedDirectly).Message);
        var request = await session.Server.ReadRequestAsync("commission_with_code");
        Assert.True(request["args"]!["network_only"]!.GetValue<bool>());
    }

    [Fact]
    public async Task WhenTheEntryIsNotKnownYetAndTheCodeNamesNeitherWay_ThenItIsSearchedOnTheNetworkWithoutWaiting()
    {
        // Arrange
        await using var session = await StartWithoutEntryAsync(capabilities: 0, isDefaultSet: true);

        // Act
        var plan = await session.Controller.PlanCommissioningAsync(QrCode, CancellationToken.None);

        // Assert
        Assert.True(plan.NetworkOnly);
        Assert.Null(plan.Problem);
    }

    [Fact]
    public async Task WhenTheEntryIsBeingWrittenAndTheServerHasADefaultDataset_ThenABluetoothOnlyCodeWaits()
    {
        // Arrange: the border router is fine, but the server does not answer the write of the entry yet
        await using var router = await StartRouterAsync(ExtendedPanId);
        await using var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.Server.ServerInfo!["thread_credentials_set"] = true;
        session.ServerExtendedPanId = "AAAAAAAAAAAAAAAA";
        session.CodeCapabilities = 2;
        session.UnansweredCommand = "set_thread_dataset";
        await session.StartControllerAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => session.CredentialCommands.Contains("set_thread_dataset"));

        // Act
        var plan = await session.Controller.PlanCommissioningAsync(QrCode, CancellationToken.None);

        // Assert
        Assert.Null(session.Controller.ThreadProblem);
        Assert.Contains("has not been passed to the Matter server yet", plan.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheEntryIsNotKnownYetAndTheServerHasNoDefaultDataset_ThenABluetoothOnlyCodeIsAddedWithoutAnEntry()
    {
        // Arrange: without a default entry no other Thread network can be used, and a Wi-Fi device needs none
        await using var session = await StartWithoutEntryAsync(capabilities: 2, isDefaultSet: false);

        // Act
        var plan = await session.Controller.PlanCommissioningAsync(QrCode, CancellationToken.None);
        await session.Controller.CommissionDeviceAsync(QrCode, CancellationToken.None);

        // Assert
        Assert.False(plan.NetworkOnly);
        Assert.Null(plan.Problem);
        var request = await session.Server.ReadRequestAsync("commission_with_code");
        Assert.False(request["args"]!["network_only"]!.GetValue<bool>());
        Assert.False(request["args"]!.AsObject().ContainsKey("thread_dataset_id"));
        Assert.False(session.Controller.IsThreadDatasetSet);
    }

    [Fact]
    public async Task WhenABluetoothOnlyCodeWaitsForTheEntry_ThenItIsPlannedWithTheEntryOnceItIsWritten()
    {
        // Arrange: only the default entry of another client is set, and the code names only Bluetooth
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Override = context =>
        {
            context.Response.StatusCode = 500;
            return Task.FromResult(true);
        };
        await using var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.Server.ServerInfo!["thread_credentials_set"] = true;
        session.Server.ServerInfo["wifi_credentials_set"] = false;
        session.CodeCapabilities = 2;
        await session.StartControllerAsync();
        await session.WaitForIdleChecksAsync();
        var before = await session.Controller.PlanCommissioningAsync(QrCode, CancellationToken.None);

        // Act
        router.Override = null;
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Home", ExtendedPanId);
        router.State = "leader";
        await session.CheckUntilAsync(() => session.Controller.GetThreadEntryId() == EntryId);
        var after = await session.Controller.PlanCommissioningAsync(QrCode, CancellationToken.None);

        // Assert
        Assert.Contains("cannot join it", before.Problem, StringComparison.Ordinal);
        Assert.Null(after.Problem);
        Assert.False(after.NetworkOnly);
    }

    [Fact]
    public async Task WhenTheKeysChangeWhileTheEntryIsRewritten_ThenCommissioningDoesNotUseTheEntryWithTheOldKeys()
    {
        // Arrange: the entry is written, the server's default entry holds another network, and the code names only Bluetooth
        await using var router = await StartRouterAsync(ExtendedPanId);
        await using var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.Server.ServerInfo!["thread_credentials_set"] = true;
        session.ServerExtendedPanId = "AAAAAAAAAAAAAAAA";
        session.CodeCapabilities = 2;
        await session.StartControllerAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.GetThreadEntryId() == EntryId);
        Assert.Null((await session.Controller.PlanCommissioningAsync(QrCode, CancellationToken.None)).Problem);

        // Act: the network keeps its extended PAN ID, so its entry, but gets new keys; the server holds the rewrite back
        session.UnansweredCommand = "set_thread_dataset";
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Home", ExtendedPanId);
        await session.CheckUntilAsync(() => session.CredentialCommands.Count(command => command == "set_thread_dataset") == 2);
        var plan = await session.Controller.PlanCommissioningAsync(QrCode, CancellationToken.None);

        // Assert
        Assert.Contains("has not been passed to the Matter server yet", plan.Problem, StringComparison.Ordinal);
    }

    private static async Task<ThreadBorderRouterTestSession> StartWithoutEntryAsync(int? capabilities, bool isDefaultSet)
    {
        var router = await FakeThreadBorderRouter.StartAsync();
        router.Override = context =>
        {
            context.Response.StatusCode = 500;
            return Task.FromResult(true);
        };
        var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.Disposables.Add(router);
        session.Server.ServerInfo!["thread_credentials_set"] = isDefaultSet;
        session.Server.ServerInfo["wifi_credentials_set"] = true;
        session.CodeCapabilities = capabilities;
        await session.StartControllerAsync();
        await session.WaitForIdleChecksAsync();
        return session;
    }

    private static async Task<FakeThreadBorderRouter> StartRouterAsync(string extendedPanId)
    {
        var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Home", extendedPanId);
        router.State = "leader";
        return router;
    }
}
