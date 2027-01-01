using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;

namespace HomeBlaze.Storage.Tests.Metadata;

public class StorageMetadataQueryTests : StorageTestBase
{
    private static JsonElement Values(string json) => JsonElement.Parse(json);

    private async Task<FluentStorageContainer> ConnectWithTaggedDeviceAndChannelAsync()
    {
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        await storage.SetMetadataAsync("Shelly", null, Values("""{ "tags": ["floor-2"] }"""), FixedPermissions.Unrestricted, CancellationToken.None);
        await storage.SetMetadataAsync("Shelly/Channels[1]", null, Values("""{ "tags": ["floor-2"] }"""), FixedPermissions.Unrestricted, CancellationToken.None);
        return storage;
    }

    [Fact]
    public async Task WhenThePermissionsDoNotReadTheMetadataOfASubject_ThenSearchMetadataLeavesItOut()
    {
        // Arrange
        var storage = await ConnectWithTaggedDeviceAndChannelAsync();
        var permissions = new TestUserPermissions
        {
            CannotRead = GetMembers(member => member.IsMetadata() && member.Parent.Subject is MetadataTestChannel)
        };

        // Act
        var matches = storage.SearchMetadata("floor-2", null, null, null, permissions);

        // Assert
        Assert.Equal(["Shelly"], matches.Select(match => match.Path));
    }

    [Fact]
    public async Task WhenThePermissionsDoNotShowASubject_ThenSearchMetadataLeavesItOut()
    {
        // Arrange
        var storage = await ConnectWithTaggedDeviceAndChannelAsync();
        var permissions = new TestUserPermissions { NotReadable = [.. GetSubjects<MetadataTestChannel>()] };

        // Act
        var matches = storage.SearchMetadata("floor-2", null, null, null, permissions);

        // Assert
        Assert.Equal(["Shelly"], matches.Select(match => match.Path));
    }

    [Fact]
    public async Task WhenThePermissionsShowMetadataWithoutTheTag_ThenSearchMetadataLeavesItOut()
    {
        // Arrange
        var storage = await ConnectWithTaggedDeviceAndChannelAsync();
        var permissions = new TestUserPermissions
        {
            ShownValues = GetMembers(member => member.Parent.Subject is MetadataTestDevice && member.IsMetadata())
                .ToDictionary(member => member, _ => (object?)ImmutableDictionary<string, JsonElement>.Empty)
        };

        // Act
        var matches = storage.SearchMetadata("floor-2", null, null, null, permissions);

        // Assert
        Assert.Equal(["Shelly/Channels[1]"], matches.Select(match => match.Path));
    }

    [Fact]
    public async Task WhenTheFirstMemberThatHoldsASubjectIsNotReadable_ThenSearchMetadataFindsItThroughAReadableOne()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var device = (MetadataTestDevice)storage.Children["Shelly"];
        device.Meters = new Dictionary<string, MetadataTestChannel> { ["Main"] = device.Channel! };
        await storage.SetMetadataAsync("Shelly/Meters[Main]", null, Values("""{ "tags": ["floor-2"] }"""), FixedPermissions.Unrestricted, CancellationToken.None);
        var permissions = new TestUserPermissions
        {
            CannotRead = GetMembers(member => member.Name == nameof(MetadataTestDevice.Channel) && member.Parent.Subject is MetadataTestDevice)
        };

        // Act
        var matches = storage.SearchMetadata("floor-2", null, null, null, permissions);

        // Assert
        Assert.Equal(["Shelly/Meters[Main]"], matches.Select(match => match.Path));
    }

    [Fact]
    public async Task WhenNoReadableMemberHoldsASubject_ThenSearchMetadataLeavesItOut()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        await storage.SetMetadataAsync("Shelly/Channel", null, Values("""{ "tags": ["floor-2"] }"""), FixedPermissions.Unrestricted, CancellationToken.None);
        var permissions = new TestUserPermissions
        {
            CannotRead = GetMembers(member => member.Name == nameof(MetadataTestDevice.Channel) && member.Parent.Subject is MetadataTestDevice)
        };

        // Act
        var matches = storage.SearchMetadata("floor-2", null, null, null, permissions);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public async Task WhenASubjectOnThePathIsNotShown_ThenSearchMetadataLeavesOutTheSubjectsBelowIt()
    {
        // Arrange
        var storage = await ConnectWithTaggedDeviceAndChannelAsync();
        var permissions = new TestUserPermissions { NotReadable = [.. GetSubjects<MetadataTestDevice>()] };

        // Act
        var matches = storage.SearchMetadata("floor-2", null, null, null, permissions);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public async Task WhenThePermissionsDenyAll_ThenTheQueriesFindNothing()
    {
        // Arrange
        var storage = await ConnectWithTaggedDeviceAndChannelAsync();

        // Act
        var matches = storage.SearchMetadata("floor-2", null, null, null, FixedPermissions.DenyAll);
        var order = storage.GetOrder(FixedPermissions.DenyAll);

        // Assert
        Assert.Empty(matches);
        Assert.Empty(order);
    }

    [Fact]
    public async Task WhenThePermissionsDoNotShowAChild_ThenGetOrderLeavesItOut()
    {
        // Arrange
        WriteFile("Pump.json", MetadataTestDevice.Serialize());
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        WriteFile("Docs/Readme.md", "# Readme");
        var storage = await ConnectAsync();
        var hidden = storage.Children["Shelly"];
        var permissions = new TestUserPermissions { NotReadable = [hidden] };

        // Act
        var order = storage.GetOrder(permissions);

        // Assert
        Assert.Equal(["Docs", "Pump"], order);
    }

    [Fact]
    public async Task WhenThePermissionsDoNotShowAChildOfAFolder_ThenItsGetOrderLeavesItOut()
    {
        // Arrange
        WriteFile("Docs/Pump.json", MetadataTestDevice.Serialize());
        WriteFile("Docs/Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var folder = Assert.IsType<VirtualFolder>(storage.Children["Docs"]);
        var hidden = folder.Children["Shelly"];
        var permissions = new TestUserPermissions { NotReadable = [hidden] };

        // Act
        var order = folder.GetOrder(permissions);

        // Assert
        Assert.Equal(["Pump"], order);
    }

    [Fact]
    public async Task WhenThePermissionsDoNotReadTheChildren_ThenGetOrderNamesNoChild()
    {
        // Arrange
        WriteFile("Pump.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var permissions = new TestUserPermissions { CannotRead = GetMembers(member => member.Name == IMetadataContainer.ChildrenPropertyName) };

        // Act
        var order = storage.GetOrder(permissions);

        // Assert
        Assert.Empty(order);
    }
}
