using System.Security.Cryptography;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Clusters;
using Namotion.Matter.Events;
using Namotion.Matter.Server;
using Namotion.Matter.Server.Protocol;
using Namotion.Matter.Testing;
using Namotion.Matter.Values;

namespace Namotion.Matter.Tests.Integration;

[Collection(MatterServerCollection.Name)]
[Trait("Category", "Integration")]
public class MatterServerIntegrationTests(MatterServerFixture fixture)
{
    private static readonly AttributePath LightOnOff = new(1, 6, 0);
    private static readonly AttributePath LightOnTime = new(1, 6, 0x4001);
    private static readonly AttributePath AccessControlList = new(0, 31, 0);
    private const ulong AddedSubject = 0x1234;

    [Fact]
    public async Task WhenConnectingOverUnixSocket_ThenServerInfoIsReceived()
    {
        // Act
        await using var controller = await MatterServerController.ConnectAsync(fixture.UnixUrl);

        // Assert
        Assert.True(controller.ServerInfo.SchemaVersion >= MatterServerMessages.MinimumServerSchemaVersion);
    }

    [Theory]
    [InlineData("MT:Y.K900C415FRI436C00", MatterDiscoveryCapabilities.None)]
    [InlineData("MT:-24J042C00KA0648G00", MatterDiscoveryCapabilities.Bluetooth)]
    public async Task WhenQrCodeIsParsed_ThenItsDiscoveryCapabilitiesAreReadAsTheServerDecodesThem(string code, MatterDiscoveryCapabilities expected)
    {
        // Arrange
        await using var controller = await MatterServerController.ConnectAsync(fixture.TcpUrl);

        // Act
        var payloads = await controller.ParseOnboardingPayloadAsync(code);

        // Assert
        Assert.Equal(expected, Assert.Single(payloads).DiscoveryCapabilities);
    }

    [Fact]
    public async Task WhenAThreadDatasetIsSetAsANamedEntry_ThenTheEntryIsListedTheDefaultStaysUnsetAndTheKeysAreNotLogged()
    {
        // Arrange: a dataset of a network that does not exist, with random keys
        await using var controller = await MatterServerController.ConnectAsync(fixture.TcpUrl);
        await controller.StartListeningAsync();
        var extendedPanId = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        var pskc = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var networkKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var dataset = $"0E080000000000010000000300000F0208{extendedPanId}030454657374" + $"0410{pskc}0510{networkKey}";

        var id = "test-" + extendedPanId.ToLowerInvariant();

        // Act
        await controller.SetThreadDatasetAsync(dataset, id);
        var credentials = await controller.GetThreadCredentialsAsync();

        // Assert: the server sends its information before it answers, so it is up to date here
        Assert.Equal(new MatterThreadCredentialSummary(id, "Test", extendedPanId), Assert.Single(credentials, entry => entry.Id == id));
        Assert.Equal(
            new MatterThreadCredentialSummary(MatterThreadCredentialSummary.DefaultId, null, null),
            Assert.Single(credentials, entry => entry.Id == MatterThreadCredentialSummary.DefaultId));
        Assert.False(controller.ServerInfo.ThreadCredentialsSet);
        Assert.False(
            fixture.Output.Contains(networkKey, StringComparison.OrdinalIgnoreCase) || fixture.Output.Contains(pskc, StringComparison.OrdinalIgnoreCase),
            "The server logged a key of the dataset.");
    }

    [Fact]
    public async Task WhenCommissioningWithAnUnknownThreadEntry_ThenTheServerRejectsItBeforeSearching()
    {
        // Arrange
        await using var controller = await MatterServerController.ConnectAsync(fixture.TcpUrl);

        // Act
        var exception = await Assert.ThrowsAsync<MatterException>(() =>
            controller.CommissionAsync(fixture.LightQrCode, networkOnly: false, threadDatasetId: "no-such-entry"));

        // Assert
        Assert.Equal(MatterErrorCode.InvalidArguments, exception.ErrorCode);
        Assert.Contains("thread_dataset_id", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenCommissioningVirtualLight_ThenItCanBeControlledAndRemoved()
    {
        // Arrange
        await using var controller = await MatterServerController.ConnectAsync(fixture.TcpUrl);
        await controller.StartListeningAsync();

        // Act: commission
        var payloads = await controller.ParseOnboardingPayloadAsync(fixture.LightManualCode);
        var qrPayloads = await controller.ParseOnboardingPayloadAsync(fixture.LightQrCode);
        // Commissioning has no request timeout, so the test bounds it. The QR code carries the full discriminator.
        using var commissioningTimeout = new CancellationTokenSource(TestTimeouts.Default);
        var node = await controller.CommissionAsync(fixture.LightQrCode, networkOnly: true, cancellationToken: commissioningTimeout.Token);

        // Assert: structure
        var payload = Assert.Single(payloads);
        Assert.Equal(fixture.LightPasscode, payload.SetupPinCode);
        Assert.Equal((byte)(fixture.LightDiscriminator >> 8), payload.ShortDiscriminator);
        var qrPayload = Assert.Single(qrPayloads);
        Assert.Equal(fixture.LightPasscode, qrPayload.SetupPinCode);
        Assert.Equal(fixture.LightDiscriminator, qrPayload.Discriminator);
        Assert.Equal("Namotion", node.Attributes[new AttributePath(0, 40, 1)].GetString());
        var deviceTypes = node.Attributes[new AttributePath(1, Descriptor.Id, Descriptor.Attributes.DeviceTypeList)];
        Assert.True(
            deviceTypes.GetList(Descriptor.DeviceTypeStruct.Read).Any(deviceType => deviceType.DeviceType == DeviceTypes.OnOffLight),
            $"Device types: {deviceTypes}");

        // Act: an unknown command name
        var unknownCommand = await Assert.ThrowsAsync<MatterException>(() => controller.InvokeAsync(node.NodeId, new CommandPath(1, 6, 2), "noSuchCommand"));

        // Assert
        Assert.Equal(MatterErrorCode.InvalidArguments, unknownCommand.ErrorCode);

        // Act: toggle, which the light confirms with an attribute report. The node from commissioning can lack values
        // until the device's first report, which then arrives as a node update.
        var wasOn = node.Attributes.TryGetValue(LightOnOff, out var onOff)
            ? onOff.GetBoolean()
            : (await WaitForAttributeAsync(controller, node.NodeId, LightOnOff, _ => true)).GetBoolean();
        await controller.InvokeAsync(node.NodeId, new CommandPath(1, 6, 2), "toggle");

        // Assert
        await WaitForAttributeAsync(controller, node.NodeId, LightOnOff, value => value.GetBoolean() != wasOn);

        // Act & Assert: generated payloads, switching off and on in the order that changes the state each time
        foreach (var turnOn in wasOn ? [true, false] : (bool[])[false, true])
        {
            await (turnOn
                ? controller.InvokeAsync(node.NodeId, new CommandPath(1, OnOff.Id, OnOff.Commands.OnWithTimedOff), OnOff.CommandNames.OnWithTimedOff,
                    new OnOff.OnWithTimedOffRequest { OnOffControl = 0, OnTime = 600, OffWaitTime = 0 })
                : controller.InvokeAsync(node.NodeId, new CommandPath(1, OnOff.Id, OnOff.Commands.OffWithEffect), OnOff.CommandNames.OffWithEffect,
                    new OnOff.OffWithEffectRequest { EffectIdentifier = OnOff.EffectIdentifierEnum.DelayedAllOff, EffectVariant = 1 }));
            await WaitForAttributeAsync(controller, node.NodeId, LightOnOff, value => value.GetBoolean() == turnOn);
        }

        // Act: write a writable attribute
        var writeError = await Record.ExceptionAsync(() =>
            controller.WriteAttributeAsync(node.NodeId, LightOnTime, MatterPayload.Create(writer => writer.WriteUInt64(10))));

        // Assert
        Assert.Null(writeError);

        // Act: write a struct attribute, whose fields are keyed by tag: the access control list with one more entry. The
        // entries read back carry the controller's own fabric index; the added one leaves it to the server.
        var accessControlList = node.Attributes.TryGetValue(AccessControlList, out var currentList)
            ? currentList
            : await WaitForAttributeAsync(controller, node.NodeId, AccessControlList, _ => true);
        var entries = accessControlList.GetList(AccessControl.AccessControlEntryStruct.Read);
        var addedEntry = new AccessControl.AccessControlEntryStruct
        {
            Privilege = AccessControl.AccessControlEntryPrivilegeEnum.View,
            AuthMode = AccessControl.AccessControlEntryAuthModeEnum.Case,
            Subjects = [AddedSubject],
            Targets = null
        };
        await controller.WriteAttributeAsync(node.NodeId, AccessControlList, MatterPayload.Create(writer =>
        {
            writer.WriteStartList();
            foreach (var entry in entries.Append(addedEntry))
            {
                entry.Write(writer);
            }

            writer.WriteEndList();
        }));

        // Assert
        var updatedList = await WaitForAttributeAsync(controller, node.NodeId, AccessControlList,
            value => value.GetList(AccessControl.AccessControlEntryStruct.Read).Count == entries.Count + 1);
        Assert.Contains(updatedList.GetList(AccessControl.AccessControlEntryStruct.Read), entry =>
            entry is { Privilege: AccessControl.AccessControlEntryPrivilegeEnum.View, Subjects: [AddedSubject], FabricIndex: not null });

        // Act: remove
        await controller.RemoveNodeAsync(node.NodeId);

        // Assert
        await WaitForEventAsync(controller, controllerEvent => controllerEvent is MatterNodeRemovedEvent removed && removed.NodeId == node.NodeId);
    }

    /// <summary>Waits for a value of the attribute, from an attribute change or from a node update that carries it.</summary>
    private static async Task<MatterValue> WaitForAttributeAsync(IMatterController controller, ulong nodeId, AttributePath path, Func<MatterValue, bool> condition)
    {
        MatterValue value = default;
        await WaitForEventAsync(controller, controllerEvent =>
        {
            switch (controllerEvent)
            {
                case MatterAttributeUpdatedEvent changed when changed.NodeId == nodeId && changed.Path == path:
                    value = changed.Value;
                    return condition(value);

                case MatterNodeUpdatedEvent updated when updated.Node.NodeId == nodeId && updated.Node.Attributes.TryGetValue(path, out value):
                    return condition(value);

                default:
                    return false;
            }
        });

        return value;
    }

    private static async Task WaitForEventAsync(IMatterController controller, Func<MatterControllerEvent, bool> condition)
    {
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        await foreach (var controllerEvent in controller.Events.ReadAllAsync(timeout.Token))
        {
            if (condition(controllerEvent))
            {
                return;
            }
        }

        throw new InvalidOperationException("The event channel completed before the expected event arrived.");
    }
}
