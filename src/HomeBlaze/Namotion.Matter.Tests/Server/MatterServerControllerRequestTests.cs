using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Server;
using Namotion.Matter.Testing;
using Namotion.Matter.Values;

namespace Namotion.Matter.Tests.Server;

public class MatterServerControllerRequestTests
{
    [Fact]
    public async Task WhenInvokingCommand_ThenRequestCarriesPathNameAndPayload()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        var payload = MatterPayload.Create(writer =>
        {
            writer.WriteStartStruct();
            writer.WriteFieldName(0, "level");
            writer.WriteUInt64(128);
            writer.WriteEndStruct();
        });

        // Act
        var response = await session.Controller.InvokeAsync(0xFFFFFFFE00000001, new CommandPath(1, 8, 4), "moveToLevelWithOnOff", payload, TimeSpan.FromSeconds(2));

        // Assert
        var request = await session.Server.ReadRequestAsync("device_command");
        var arguments = request["args"]!;
        Assert.Equal(0xFFFFFFFE00000001, arguments["node_id"]!.GetValue<ulong>());
        Assert.Equal(1, arguments["endpoint_id"]!.GetValue<int>());
        Assert.Equal(8, arguments["cluster_id"]!.GetValue<int>());
        Assert.Equal("moveToLevelWithOnOff", arguments["command_name"]!.GetValue<string>());
        Assert.Equal(128, arguments["payload"]!["level"]!.GetValue<int>());
        Assert.Equal(2000, arguments["timed_request_timeout_ms"]!.GetValue<int>());
        Assert.True(response.IsNull);
    }

    [Fact]
    public async Task WhenInvokingWithoutPayload_ThenEmptyPayloadIsSent()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();

        // Act
        await session.Controller.InvokeAsync(1, new CommandPath(1, 6, 2), "toggle");

        // Assert
        var request = await session.Server.ReadRequestAsync("device_command");
        Assert.Equal("{}", request["args"]!["payload"]!.ToJsonString());
        Assert.Null(request["args"]!["timed_request_timeout_ms"]);
    }

    [Theory]
    [InlineData(-1.0)]
    [InlineData(0.0)] // the server treats 0 as not timed, which null expresses
    [InlineData(0.5)] // would be sent as 0
    [InlineData(65536.0)]
    public async Task WhenTimedRequestTimeoutIsOutOfRange_ThenArgumentOutOfRangeExceptionIsThrown(double milliseconds)
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.Controller.InvokeAsync(1, new CommandPath(1, 257, 0), "lockDoor", timedRequestTimeout: TimeSpan.FromMilliseconds(milliseconds)));
    }

    [Fact]
    public async Task WhenServerAnswersWithError_ThenMatterExceptionCarriesStatusAndReason()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.Handler = _ => throw new FakeMatterServerErrorException(new JsonObject
        {
            ["error_code"] = 1,
            ["details"] = "Wrong code",
            ["status"] = 2,
            ["cluster_status"] = 3,
            ["reason"] = "passcode-mismatch"
        });

        // Act & Assert
        var exception = await Assert.ThrowsAsync<MatterException>(() => session.Controller.CommissionAsync("34970112332", networkOnly: true));
        Assert.Equal(MatterErrorCode.NodeCommissionFailed, exception.ErrorCode);
        Assert.Equal("Wrong code", exception.Message);
        Assert.Equal(2, exception.Status);
        Assert.Equal(3, exception.ClusterStatus);
        Assert.Equal(MatterCommissioningFailureReason.PasscodeMismatch, exception.CommissioningFailureReason);
    }

    [Fact]
    public async Task WhenDeviceRejectsWrite_ThenMatterExceptionCarriesStatus()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.Handler = _ => new JsonArray(new JsonObject
        {
            ["Path"] = new JsonObject { ["EndpointId"] = 1, ["ClusterId"] = 6, ["AttributeId"] = 16385 },
            ["Status"] = 135
        });
        var value = MatterPayload.Create(writer => writer.WriteUInt64(10));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<MatterException>(() => session.Controller.WriteAttributeAsync(1, new AttributePath(1, 6, 16385), value));
        Assert.Equal(135, exception.Status);
        var request = await session.Server.ReadRequestAsync("write_attribute");
        Assert.Equal("1/6/16385", request["args"]!["attribute_path"]!.GetValue<string>());
        Assert.Equal(10, request["args"]!["value"]!.GetValue<int>());
    }

    [Fact]
    public async Task WhenWritingStructAttribute_ThenFieldsAreKeyedByTagWhileCommandFieldsAreKeyedByName()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        var entry = MatterPayload.Create(writer =>
        {
            writer.WriteStartStruct();
            writer.WriteFieldName(1, "privilege");
            writer.WriteUInt64(5);
            writer.WriteFieldName(2, "authMode");
            writer.WriteUInt64(2);
            writer.WriteEndStruct();
        });

        // Act
        await session.Controller.WriteAttributeAsync(1, new AttributePath(0, 31, 0), entry);
        await session.Controller.InvokeAsync(1, new CommandPath(0, 31, 0), "command", entry);

        // Assert
        var write = await session.Server.ReadRequestAsync("write_attribute");
        Assert.Equal("{\"1\":5,\"2\":2}", write["args"]!["value"]!.ToJsonString());
        var command = await session.Server.ReadRequestAsync("device_command");
        Assert.Equal("{\"privilege\":5,\"authMode\":2}", command["args"]!["payload"]!.ToJsonString());
    }

    [Fact]
    public async Task WhenWriteIsAnsweredWithoutStatusList_ThenItSucceeds()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();

        // Act: the fake answers with null
        var exception = await Record.ExceptionAsync(() =>
            session.Controller.WriteAttributeAsync(1, new AttributePath(0, 6, 16385), MatterPayload.Create(writer => writer.WriteUInt64(10))));

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public async Task WhenServerAnswersWithMalformedError_ThenOnlyThatRequestFails()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "remove_node"
            ? throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = "not a number" })
            : new JsonObject { ["type"] = "manual", ["setup_pin_code"] = 20202021 };

        // Act
        var exception = await Assert.ThrowsAsync<MatterException>(() => session.Controller.RemoveNodeAsync(1));
        var payloads = await session.Controller.ParseOnboardingPayloadAsync("34970112332");

        // Assert
        Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.Equal(20202021u, Assert.Single(payloads).SetupPinCode);
    }

    [Fact]
    public async Task WhenParsingManualCode_ThenPayloadIsRead()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.Handler = _ => new JsonObject { ["type"] = "manual", ["short_discriminator"] = 15, ["setup_pin_code"] = 20202021 };

        // Act
        var payloads = await session.Controller.ParseOnboardingPayloadAsync("34970112332");

        // Assert
        var payload = Assert.Single(payloads);
        Assert.Equal(new MatterOnboardingPayload(20202021, null, 15, null, null, null), payload);
    }

    [Fact]
    public async Task WhenParsingQrCode_ThenEveryPayloadIsRead()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.Handler = _ => new JsonObject
        {
            ["type"] = "qr",
            ["payloads"] = new JsonArray(new JsonObject
            {
                ["version"] = 0, ["vendor_id"] = 65521, ["product_id"] = 32768, ["flow_type"] = 0,
                ["discovery_capabilities"] = 4, ["discriminator"] = 3840, ["setup_pin_code"] = 20202021
            })
        };

        // Act
        var payloads = await session.Controller.ParseOnboardingPayloadAsync("MT:Y.K9042C00KA0648G00");

        // Assert
        var payload = Assert.Single(payloads);
        Assert.Equal(new MatterOnboardingPayload(20202021, 3840, null, 65521, 32768, MatterDiscoveryCapabilities.OnNetwork), payload);
    }

    [Fact]
    public async Task WhenSettingCredentials_ThenArgumentsAreSent()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();

        // Act
        await session.Controller.SetWifiCredentialsAsync("home", "secret");
        await session.Controller.SetThreadDatasetAsync("0e080000000000010000");

        // Assert
        var wifi = await session.Server.ReadRequestAsync("set_wifi_credentials");
        Assert.Equal("home", wifi["args"]!["ssid"]!.GetValue<string>());
        Assert.Equal("secret", wifi["args"]!["credentials"]!.GetValue<string>());
        var thread = await session.Server.ReadRequestAsync("set_thread_dataset");
        Assert.Equal("0e080000000000010000", thread["args"]!["dataset"]!.GetValue<string>());
        Assert.False(thread["args"]!.AsObject().ContainsKey("id"));
    }

    [Fact]
    public async Task WhenAThreadEntryIsNamed_ThenItsIdIsSentWithTheDatasetAndWhenCommissioning()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "commission_with_code"
            ? new JsonObject { ["node_id"] = 5, ["available"] = true, ["attributes"] = new JsonObject(), ["endpoint_parents"] = new JsonObject() }
            : null;

        // Act
        await session.Controller.SetThreadDatasetAsync("0e080000000000010000", id: "home");
        await session.Controller.CommissionAsync("34970112332", networkOnly: false, threadDatasetId: "home");
        await session.Controller.CommissionAsync("34970112332", networkOnly: false);

        // Assert
        var thread = await session.Server.ReadRequestAsync("set_thread_dataset");
        Assert.Equal("home", thread["args"]!["id"]!.GetValue<string>());
        var named = await session.Server.ReadRequestAsync("commission_with_code");
        Assert.Equal("home", named["args"]!["thread_dataset_id"]!.GetValue<string>());
        var unnamed = await session.Server.ReadRequestAsync("commission_with_code");
        Assert.False(unnamed["args"]!.AsObject().ContainsKey("thread_dataset_id"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task WhenAThreadEntryIdIsEmpty_ThenNothingIsSent(string id)
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => session.Controller.SetThreadDatasetAsync("0e080000000000010000", id));
        await Assert.ThrowsAsync<ArgumentException>(() => session.Controller.CommissionAsync("34970112332", networkOnly: false, threadDatasetId: id));
        Assert.False(session.Server.Requests.Reader.TryRead(out _));
    }

    [Fact]
    public async Task WhenGettingThreadCredentials_ThenSummariesAreReadAndMissingValuesAreNull()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.Handler = _ => new JsonObject
        {
            ["wifi"] = new JsonArray(new JsonObject { ["id"] = "default", ["ssid"] = "" }),
            ["thread"] = new JsonArray(
                new JsonObject { ["id"] = "default" },
                new JsonObject { ["id"] = "Other", ["networkName"] = "Home-1A2B", ["extPanId"] = "1122334455667788" })
        };

        // Act
        var credentials = await session.Controller.GetThreadCredentialsAsync();

        // Assert
        Assert.Equal(
            [
                new MatterThreadCredentialSummary(MatterThreadCredentialSummary.DefaultId, null, null),
                new MatterThreadCredentialSummary("Other", "Home-1A2B", "1122334455667788")
            ],
            credentials);
        Assert.Equal("get_all_credentials", (await session.Server.ReadRequestAsync("get_all_credentials"))["command"]!.GetValue<string>());
    }

    [Fact]
    public async Task WhenServerDoesNotAnswer_ThenRequestTimesOut()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        var options = new MatterServerOptions { TimeProvider = timeProvider };
        await using var session = await FakeMatterServer.StartAndConnectAsync(options);
        session.Server.LeaveUnansweredRequestsOpen = true;
        var request = session.Controller.RemoveNodeAsync(1);
        await session.WaitForEarlierSendsAsync();

        // Act
        timeProvider.Advance(options.RequestTimeout);

        // Assert
        var exception = await Assert.ThrowsAsync<TimeoutException>(() => request.WaitAsync(TestTimeouts.Default));
        Assert.Contains("remove_node", exception.Message);
    }

    [Theory]
    [InlineData("[1,2,}")]
    [InlineData("not json")]
    public async Task WhenAnswerIsNotValidJson_ThenRequestFailsWithMatterExceptionAndConnectionStaysUsable(string result)
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.LeaveUnansweredRequestsOpen = true;
        var request = session.Controller.RemoveNodeAsync(1);
        var openRequest = await session.Server.ReadRequestAsync("remove_node");

        // Act
        await session.Server.SendRawAsync($"{{\"message_id\":\"{openRequest["message_id"]}\",\"result\":{result}}}");

        // Assert
        var exception = await Assert.ThrowsAsync<MatterException>(() => request.WaitAsync(TestTimeouts.Default));
        Assert.Contains("remove_node", exception.Message);
        Assert.IsAssignableFrom<System.Text.Json.JsonException>(exception.InnerException);
        await session.WaitForEarlierSendsAsync();
    }

    [Fact]
    public async Task WhenAnswerNestsDeeperThanTheParserAllows_ThenRequestFailsWithMatterException()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.LeaveUnansweredRequestsOpen = true;
        var request = session.Controller.RemoveNodeAsync(1);
        var openRequest = await session.Server.ReadRequestAsync("remove_node");
        var deepResult = new string('[', 100) + new string(']', 100);

        // Act: the message ID follows the deep value, so only a reader without the parser's depth limit finds it
        await session.Server.SendRawAsync($"{{\"result\":{deepResult},\"message_id\":\"{openRequest["message_id"]}\"}}");

        // Assert
        var exception = await Assert.ThrowsAsync<MatterException>(() => request.WaitAsync(TestTimeouts.Default));
        Assert.IsAssignableFrom<System.Text.Json.JsonException>(exception.InnerException);
    }

    [Fact]
    public async Task WhenConcurrentRequestsAreAnsweredOutOfOrder_ThenEachGetsItsOwnResult()
    {
        // Arrange
        const int requestCount = 20;
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.LeaveUnansweredRequestsOpen = true;
        var codes = Enumerable.Range(1, requestCount).Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray();

        // Act
        var resultsTask = Task.WhenAll(codes.Select(code => session.Controller.ParseOnboardingPayloadAsync(code)));
        var requests = new List<JsonObject>();
        while (requests.Count < requestCount)
        {
            requests.Add(await session.Server.Requests.Reader.ReadWithTimeoutAsync());
        }

        for (var index = requests.Count - 1; index >= 0; index--)
        {
            var code = requests[index]["args"]!["code"]!.GetValue<string>();
            await session.Server.AnswerAsync(requests[index], new JsonObject { ["type"] = "manual", ["setup_pin_code"] = uint.Parse(code, CultureInfo.InvariantCulture) });
        }

        var results = await resultsTask;

        // Assert
        Assert.Equal(Enumerable.Range(1, requestCount).Select(index => (uint)index), results.Select(payloads => payloads[0].SetupPinCode));
    }

    [Fact]
    public async Task WhenNodeIdIsGroupId_ThenArgumentOutOfRangeExceptionIsThrown()
    {
        // Arrange
        const ulong groupNodeId = 0xFFFFFFFFFFFF0001;
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        var value = MatterPayload.Create(writer => writer.WriteUInt64(10));

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.Controller.WriteAttributeAsync(groupNodeId, new AttributePath(1, 6, 16385), value));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.Controller.InvokeAsync(groupNodeId, new CommandPath(1, 6, 2), "toggle"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.Controller.RemoveNodeAsync(groupNodeId));
    }

    [Theory]
    [InlineData("start_listening")]
    [InlineData("parse_onboarding_payload")]
    [InlineData("commission_with_code")]
    [InlineData("write_attribute")]
    [InlineData("write_attribute with a cluster status out of range")]
    public async Task WhenResultIsMalformed_ThenMatterExceptionWrapsTheReadError(string testCase)
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.Handler = _ => testCase switch
        {
            "write_attribute" => new JsonArray(new JsonObject { ["Status"] = "busy" }),
            "write_attribute with a cluster status out of range" => new JsonArray(new JsonObject { ["Status"] = 1, ["ClusterStatus"] = 1e20 }),
            _ => new JsonObject { ["unexpected"] = true }
        };
        var value = MatterPayload.Create(writer => writer.WriteUInt64(10));

        // Act
        var exception = await Assert.ThrowsAsync<MatterException>(() => testCase switch
        {
            "start_listening" => session.Controller.StartListeningAsync(),
            "parse_onboarding_payload" => session.Controller.ParseOnboardingPayloadAsync("34970112332"),
            "commission_with_code" => session.Controller.CommissionAsync("34970112332", networkOnly: true).WaitAsync(TestTimeouts.Default),
            _ => session.Controller.WriteAttributeAsync(1, new AttributePath(1, 6, 16385), value)
        });

        // Assert
        Assert.Contains(testCase.Split(' ')[0], exception.Message);
        Assert.NotNull(exception.InnerException);
        if (testCase == "start_listening")
        {
            // Events without their snapshot must not be applied, so the connection is closed.
            var closeError = await Assert.ThrowsAsync<WebSocketException>(() => session.Controller.Events.WaitForCompletionAsync());
            Assert.Same(exception, closeError.InnerException);
        }
    }

    [Fact]
    public async Task WhenInvokingWithNestedStruct_ThenNestedFieldsAreKeyedByName()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        var payload = MatterPayload.Create(writer =>
        {
            writer.WriteStartStruct();
            writer.WriteFieldName(0, "credential");
            writer.WriteStartStruct();
            writer.WriteFieldName(0, "credentialType");
            writer.WriteUInt64(1);
            writer.WriteFieldName(1, "credentialIndex");
            writer.WriteUInt64(2);
            writer.WriteEndStruct();
            writer.WriteEndStruct();
        });

        // Act
        await session.Controller.InvokeAsync(1, new CommandPath(1, 257, 38), "getCredentialStatus", payload);

        // Assert
        var request = await session.Server.ReadRequestAsync("device_command");
        Assert.Equal("{\"credential\":{\"credentialType\":1,\"credentialIndex\":2}}", request["args"]!["payload"]!.ToJsonString());
    }

    [Theory]
    [InlineData("{\"message_id\":\"\\ud800\",\"result\":[1,}")] // a lone surrogate before invalid JSON
    [InlineData("{\"message_id\":7,\"result\":null}")] // a message ID that is not a string
    public async Task WhenAnswerHasAnUnreadableMessageId_ThenItIsSkippedAndConnectionStaysUsable(string message)
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();

        // Act
        await session.Server.SendRawAsync(message);

        // Assert
        await session.WaitForEarlierSendsAsync();
        Assert.False(session.Controller.Events.Completion.IsCompleted);
    }

    [Fact]
    public async Task WhenConnectionIsLostWhileRequestIsPending_ThenRequestFailsWithWebSocketException()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.LeaveUnansweredRequestsOpen = true;
        var request = session.Controller.RemoveNodeAsync(1);
        await session.Server.ReadRequestAsync("remove_node");

        // Act
        session.Server.CloseClient();

        // Assert
        var exception = await Assert.ThrowsAsync<WebSocketException>(() => request);
        var closeError = await Assert.ThrowsAsync<WebSocketException>(() => session.Controller.Events.WaitForCompletionAsync());
        Assert.Same(closeError, exception.InnerException);
    }

    [Fact]
    public async Task WhenControllerIsDisposedWhileRequestIsPending_ThenRequestThrowsObjectDisposedException()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.LeaveUnansweredRequestsOpen = true;
        var request = session.Controller.RemoveNodeAsync(1);
        await session.Server.ReadRequestAsync("remove_node");

        // Act
        await session.Controller.DisposeAsync();

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => request);
        await session.Controller.Events.WaitForCompletionAsync();
    }

    [Fact]
    public async Task WhenCallerCancelsRequest_ThenOperationCanceledExceptionIsThrownAndConnectionStaysUsable()
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        session.Server.LeaveUnansweredRequestsOpen = true;
        using var cancellation = new CancellationTokenSource();
        var request = session.Controller.RemoveNodeAsync(1, cancellation.Token);
        var openRequest = await session.Server.ReadRequestAsync("remove_node");

        // Act
        await cancellation.CancelAsync();

        // Assert
        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        await session.Server.AnswerAsync(openRequest, null);
        var payloads = session.Controller.ParseOnboardingPayloadAsync("34970112332");
        await session.Server.AnswerAsync(await session.Server.ReadRequestAsync("parse_onboarding_payload"), new JsonObject { ["type"] = "manual", ["setup_pin_code"] = 20202021 });
        Assert.Equal(20202021u, Assert.Single(await payloads).SetupPinCode);
    }

    [Fact]
    public async Task WhenCommissioningIsCanceled_ThenOperationCanceledExceptionIsThrown()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        var options = new MatterServerOptions { TimeProvider = timeProvider };
        await using var session = await FakeMatterServer.StartAndConnectAsync(options);
        session.Server.LeaveUnansweredRequestsOpen = true;
        using var cancellation = new CancellationTokenSource();
        var commissioning = session.Controller.CommissionAsync("34970112332", networkOnly: true, cancellationToken: cancellation.Token);
        var removal = session.Controller.RemoveNodeAsync(1);
        await session.WaitForEarlierSendsAsync();

        // A request sent later times out, while commissioning, which has no request timeout, keeps waiting
        timeProvider.Advance(options.RequestTimeout);
        await Assert.ThrowsAsync<TimeoutException>(() => removal.WaitAsync(TestTimeouts.Default));
        Assert.False(commissioning.IsCompleted);

        // Act
        await cancellation.CancelAsync();

        // Assert
        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => commissioning.WaitAsync(TestTimeouts.Default));
        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    [UnixSocketBufferFact]
    public async Task WhenSendTimesOut_ThenRequestTimesOutAndConnectionFails()
    {
        // Arrange: a Unix socket has a small fixed send buffer, so a large request blocks while the server does not read
        var timeProvider = new FakeTimeProvider();
        var options = new MatterServerOptions { TimeProvider = timeProvider };
        await using var session = await FakeMatterServer.StartAndConnectAsync(options, useUnixSocket: true);
        session.Server.PauseReceiving = true;
        var largeValue = MatterPayload.Create(writer => writer.WriteBytes(new byte[12 * 1024 * 1024]));

        // The write returns its task once the send blocks, so the send timeout is registered before the time advances.
        var write = session.Controller.WriteAttributeAsync(1, new AttributePath(1, 6, 16385), largeValue);

        // Act
        timeProvider.Advance(options.RequestTimeout);

        // Assert
        var exception = await Assert.ThrowsAsync<TimeoutException>(() => write.WaitAsync(TestTimeouts.Default));
        Assert.Contains("accept", exception.Message);
        var closeError = await Assert.ThrowsAsync<TimeoutException>(() => session.Controller.Events.WaitForCompletionAsync());
        var later = await Assert.ThrowsAsync<WebSocketException>(() => session.Controller.RemoveNodeAsync(1));
        Assert.Same(closeError, later.InnerException);
    }

    [UnixSocketBufferFact]
    public async Task WhenRequestIsCanceledWhileItsSendIsBlocked_ThenItThrowsTimeoutExceptionAfterTheSendTimeout()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        var options = new MatterServerOptions { TimeProvider = timeProvider };
        await using var session = await FakeMatterServer.StartAndConnectAsync(options, useUnixSocket: true);
        session.Server.PauseReceiving = true;
        var largeValue = MatterPayload.Create(writer => writer.WriteBytes(new byte[12 * 1024 * 1024]));
        using var cancellation = new CancellationTokenSource();
        var write = session.Controller.WriteAttributeAsync(1, new AttributePath(1, 6, 16385), largeValue, cancellation.Token);

        // Act: canceling does not interrupt the send, so the request ends with the send timeout
        await cancellation.CancelAsync();
        timeProvider.Advance(options.RequestTimeout);

        // Assert
        var exception = await Assert.ThrowsAsync<TimeoutException>(() => write.WaitAsync(TestTimeouts.Default));
        Assert.Contains("accept", exception.Message);
    }

    [Fact]
    public async Task WhenServerStopsAnsweringPings_ThenKeepAliveFailsTheConnection()
    {
        // Arrange: a WebSocket server answers pings only while it reads, so one that stops reading misses them
        // The keep-alive runs on the system clock; the bounds are generous, so a starved thread pool on a CI runner does
        // not abort the connection before the request is read.
        var options = new MatterServerOptions { KeepAliveInterval = TimeSpan.FromSeconds(1), KeepAliveTimeout = TimeSpan.FromSeconds(5) };
        await using var session = await FakeMatterServer.StartAndConnectAsync(options);
        session.Server.LeaveUnansweredRequestsOpen = true;
        session.Server.PauseReceiving = true;

        // Act: the request is the last message the server reads
        var request = session.Controller.RemoveNodeAsync(1);
        await session.Server.ReadRequestAsync("remove_node");

        // Assert
        var closeError = await Assert.ThrowsAsync<WebSocketException>(() => session.Controller.Events.WaitForCompletionAsync());
        var exception = await Assert.ThrowsAsync<WebSocketException>(() => request);
        Assert.Same(closeError, exception.InnerException);
    }

    [Theory]
    [InlineData("writes no value")]
    [InlineData("writes two values")]
    [InlineData("leaves a struct open")]
    [InlineData("closes a struct it did not open")]
    [InlineData("closes a struct with the end of a list")]
    [InlineData("closes a list with the end of a struct")]
    [InlineData("writes a field name before the value")]
    [InlineData("writes a field name after the value")]
    [InlineData("writes a field name inside a list")]
    [InlineData("writes a struct field without a name")]
    [InlineData("writes a field name without a value")]
    [InlineData("nests lists deeper than 64 levels")]
    public async Task WhenPayloadIsMalformed_ThenArgumentExceptionIsThrownBeforeSending(string mistake)
    {
        // Arrange
        await using var session = await FakeMatterServer.StartAndConnectAsync();
        var payload = MatterPayload.Create(writer =>
        {
            switch (mistake)
            {
                case "writes no value":
                    break;
                case "writes two values":
                    writer.WriteUInt64(1);
                    writer.WriteUInt64(2);
                    break;
                case "leaves a struct open":
                    writer.WriteStartStruct();
                    writer.WriteFieldName(0, "level");
                    writer.WriteUInt64(1);
                    break;
                case "closes a struct it did not open":
                    writer.WriteUInt64(1);
                    writer.WriteEndStruct();
                    break;
                case "closes a struct with the end of a list":
                    writer.WriteStartStruct();
                    writer.WriteEndList();
                    break;
                case "closes a list with the end of a struct":
                    writer.WriteStartList();
                    writer.WriteEndStruct();
                    break;
                case "writes a field name before the value":
                    writer.WriteFieldName(0, "level");
                    writer.WriteUInt64(1);
                    break;
                case "writes a field name after the value":
                    writer.WriteUInt64(1);
                    writer.WriteFieldName(0, "level");
                    break;
                case "writes a field name inside a list":
                    writer.WriteStartList();
                    writer.WriteFieldName(0, "level");
                    writer.WriteUInt64(1);
                    writer.WriteEndList();
                    break;
                case "writes a struct field without a name":
                    writer.WriteStartStruct();
                    writer.WriteUInt64(1);
                    writer.WriteEndStruct();
                    break;
                case "writes a field name without a value":
                    writer.WriteStartStruct();
                    writer.WriteFieldName(0, "level");
                    writer.WriteEndStruct();
                    break;
                case "nests lists deeper than 64 levels":
                    for (var level = 0; level < 65; level++)
                    {
                        writer.WriteStartList();
                    }

                    for (var level = 0; level < 65; level++)
                    {
                        writer.WriteEndList();
                    }

                    break;
                default:
                    Assert.Fail($"Unknown case '{mistake}'.");
                    break;
            }
        });

        // Act
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => session.Controller.InvokeAsync(1, new CommandPath(1, 8, 0), "moveToLevel", payload));

        // Assert: the next command is the first one the server receives
        Assert.Equal("payload", exception.ParamName);
        await session.Controller.InvokeAsync(1, new CommandPath(1, 6, 2), "toggle");
        var request = await session.Server.ReadRequestAsync("device_command");
        Assert.Equal("toggle", request["args"]!["command_name"]!.GetValue<string>());
    }
}
