using Namotion.Interceptor.Testing;
using Namotion.Matter.Commissioning;
using Namotion.Matter.Events;
using Namotion.Matter.Server.Protocol;
using Namotion.Matter.Server;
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
    public async Task WhenCommissioningVirtualLight_ThenItCanBeControlledAndRemoved()
    {
        // Arrange
        await using var controller = await MatterServerController.ConnectAsync(fixture.TcpUrl);
        await controller.StartListeningAsync();

        // Act: commission
        var payloads = await controller.ParseOnboardingPayloadAsync(fixture.LightManualCode);
        // Commissioning has no request timeout, so the test bounds it.
        using var commissioningTimeout = new CancellationTokenSource(TestTimeouts.Default);
        var node = await controller.CommissionAsync(fixture.LightManualCode, networkOnly: true, commissioningTimeout.Token);

        // Assert: structure
        var payload = Assert.Single(payloads);
        Assert.Equal(fixture.LightPasscode, payload.SetupPinCode);
        Assert.Equal((byte)(fixture.LightDiscriminator >> 8), payload.ShortDiscriminator);
        Assert.Equal("Namotion", node.Attributes[new AttributePath(0, 40, 1)].GetString());
        var deviceTypes = node.Attributes[new AttributePath(1, 29, 0)];
        var hasOnOffLight = false;
        foreach (var deviceType in deviceTypes.EnumerateList())
        {
            hasOnOffLight |= deviceType.TryGetField(0, "deviceType", out var id) && id.GetUInt64() == 0x0100;
        }

        Assert.True(hasOnOffLight, $"Device types: {deviceTypes}");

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

        // Act: write a writable attribute
        var writeError = await Record.ExceptionAsync(() =>
            controller.WriteAttributeAsync(node.NodeId, LightOnTime, MatterPayload.Create(writer => writer.WriteUInt64(10))));

        // Assert
        Assert.Null(writeError);

        // Act: write a struct attribute, whose fields are keyed by tag: the access control list with one more entry
        var accessControlList = node.Attributes.TryGetValue(AccessControlList, out var currentList)
            ? currentList
            : await WaitForAttributeAsync(controller, node.NodeId, AccessControlList, _ => true);
        await controller.WriteAttributeAsync(node.NodeId, AccessControlList, MatterPayload.Create(writer =>
        {
            writer.WriteStartList();
            foreach (var entry in accessControlList.EnumerateList())
            {
                WriteAccessControlEntry(writer, entry);
            }

            WriteAccessControlEntry(writer, privilege: 1, authMode: 2, subject: AddedSubject);
            writer.WriteEndList();
        }));

        // Assert
        var updatedList = await WaitForAttributeAsync(controller, node.NodeId, AccessControlList,
            value => value.GetListLength() == accessControlList.GetListLength() + 1);
        Assert.True(HasViewEntryForAddedSubject(updatedList), $"Access control list: {updatedList}");

        // Act: remove
        await controller.RemoveNodeAsync(node.NodeId);

        // Assert
        await WaitForEventAsync(controller, controllerEvent => controllerEvent is MatterNodeRemovedEvent removed && removed.NodeId == node.NodeId);
    }

    private static bool HasViewEntryForAddedSubject(MatterValue accessControlList)
    {
        foreach (var entry in accessControlList.EnumerateList())
        {
            if (entry.TryGetField(1, "privilege", out var privilege) && privilege.GetUInt64() == 1 &&
                entry.TryGetField(3, "subjects", out var subjects) && IsOnlyAddedSubject(subjects))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsOnlyAddedSubject(MatterValue subjects)
    {
        var count = 0;
        var hasAddedSubject = false;
        foreach (var subject in subjects.EnumerateList())
        {
            count++;
            hasAddedSubject |= subject.GetUInt64() == AddedSubject;
        }

        return count == 1 && hasAddedSubject;
    }

    /// <summary>Writes an access control entry the device reported, keyed by tag; the fabric index is left to the server.</summary>
    private static void WriteAccessControlEntry(IMatterValueWriter writer, MatterValue entry)
    {
        Assert.True(entry.TryGetField(1, "privilege", out var privilege));
        Assert.True(entry.TryGetField(2, "authMode", out var authMode));
        Assert.True(entry.TryGetField(3, "subjects", out var subjects));
        Assert.True(entry.TryGetField(4, "targets", out var targets));
        Assert.True(targets.IsNull, $"Only entries without targets are copied: {entry}");

        writer.WriteStartStruct();
        writer.WriteFieldName(1, "privilege");
        writer.WriteUInt64(privilege.GetUInt64());
        writer.WriteFieldName(2, "authMode");
        writer.WriteUInt64(authMode.GetUInt64());
        writer.WriteFieldName(3, "subjects");
        if (subjects.IsNull)
        {
            writer.WriteNull();
        }
        else
        {
            writer.WriteStartList();
            foreach (var subject in subjects.EnumerateList())
            {
                writer.WriteUInt64(subject.GetUInt64());
            }

            writer.WriteEndList();
        }

        writer.WriteFieldName(4, "targets");
        writer.WriteNull();
        writer.WriteEndStruct();
    }

    private static void WriteAccessControlEntry(IMatterValueWriter writer, ulong privilege, ulong authMode, ulong subject)
    {
        writer.WriteStartStruct();
        writer.WriteFieldName(1, "privilege");
        writer.WriteUInt64(privilege);
        writer.WriteFieldName(2, "authMode");
        writer.WriteUInt64(authMode);
        writer.WriteFieldName(3, "subjects");
        writer.WriteStartList();
        writer.WriteUInt64(subject);
        writer.WriteEndList();
        writer.WriteFieldName(4, "targets");
        writer.WriteNull();
        writer.WriteEndStruct();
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
