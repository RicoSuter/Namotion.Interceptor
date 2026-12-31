using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Storage.Tests.Metadata;

public class StorageMetadataApplyTests : StorageTestBase
{
    private const string LoneSurrogateContent = """{ "navTitle": "Pump", "note": { "text": "\ud800" } }""";

    private static JsonElement Values(string json) => JsonElement.Parse(json);

    private string ReadText(string relativePath) => File.ReadAllText(GetFullPath(relativePath));

    private static RegisteredSubjectProperty GetProperty(IInterceptorSubject subject, string name)
        => subject.TryGetRegisteredSubject()!.TryGetProperty(name)!;

    [Fact]
    public async Task WhenASidecarHasEntries_ThenTheStoredSubjectTheSubjectsInsideItAndTheirPropertiesHaveTheirMetadata()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        WriteFile("Shelly.metadata.json", """
            {
              "navTitle": "Shelly Pro 4PM",
              "$subjects": {
                "Channel": { "navTitle": "Pump relay" },
                "Channels[0]": { "navTitle": "Hall light" },
                "Meters['Main']": { "area": "Utility room" }
              },
              "$properties": {
                "Firmware": { "comment": "auto-update disabled" },
                "Channels/0/Power": { "comment": "includes the hall heater" }
              }
            }
            """);

        // Act
        var storage = await ConnectAsync();

        // Assert
        var device = Assert.IsType<MetadataTestDevice>(storage.Children["Shelly"]);
        Assert.Equal("Shelly Pro 4PM", device.GetMetadata().GetString(MetadataKeys.NavigationTitle));
        Assert.Equal("Pump relay", device.Channel!.GetMetadata().GetString(MetadataKeys.NavigationTitle));
        Assert.Equal("Hall light", device.Channels[0].GetMetadata().GetString(MetadataKeys.NavigationTitle));
        Assert.Null(device.Channels[1].GetMetadata());
        Assert.Equal("Utility room", device.Meters["Main"].GetMetadata().GetString("area"));
        Assert.Equal("auto-update disabled", GetProperty(device, nameof(MetadataTestDevice.Firmware)).GetMetadata().GetString("comment"));
        Assert.Equal("includes the hall heater", GetProperty(device.Channels[0], nameof(MetadataTestChannel.Power)).GetMetadata().GetString("comment"));
        Assert.Null(GetProperty(device.Channels[1], nameof(MetadataTestChannel.Power)).GetMetadata());
    }

    [Fact]
    public async Task WhenAnEntryIsRemovedFromTheFile_ThenItsTargetHasNoMetadata()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        WriteFile("Shelly.metadata.json", """{ "$subjects": { "Channels[0]": { "navTitle": "Hall light" } }, "$properties": { "Firmware": { "comment": "old" } } }""");
        var storage = await ConnectAsync();
        var device = Assert.IsType<MetadataTestDevice>(storage.Children["Shelly"]);
        WriteFile("Shelly.metadata.json", """{ "navTitle": "Shelly" }""");

        // Act
        await storage.ReconcileAsync(Named("Shelly.metadata.json"));

        // Assert
        Assert.Equal("Shelly", device.GetMetadata().GetString(MetadataKeys.NavigationTitle));
        Assert.Null(device.Channels[0].GetMetadata());
        Assert.Null(GetProperty(device, nameof(MetadataTestDevice.Firmware)).GetMetadata());
    }

    [Fact]
    public async Task WhenMetadataOfANestedSubjectAndOfItsPropertyIsSet_ThenTheSidecarHasTheirEntriesAndTheRegistryHasTheValues()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var device = Assert.IsType<MetadataTestDevice>(storage.Children["Shelly"]);

        // Act
        await storage.SetMetadataAsync(device.Channels[0], null, Values("""{ "navTitle": "Hall light" }"""), CancellationToken.None);
        await storage.SetMetadataAsync(device.Channels[0], nameof(MetadataTestChannel.Power), Values("""{ "comment": "includes the hall heater" }"""), CancellationToken.None);
        await storage.SetMetadataAsync(device, nameof(MetadataTestDevice.Firmware), Values("""{ "comment": "auto-update disabled" }"""), CancellationToken.None);
        await storage.SetMetadataAsync(device.Meters["Main"], null, Values("""{ "area": "Utility room" }"""), CancellationToken.None);

        // Assert
        Assert.Equal(
            """
            {
              "$subjects": {
                "Channels[0]": {
                  "navTitle": "Hall light"
                },
                "Meters[Main]": {
                  "area": "Utility room"
                }
              },
              "$properties": {
                "Channels[0]/Power": {
                  "comment": "includes the hall heater"
                },
                "Firmware": {
                  "comment": "auto-update disabled"
                }
              }
            }

            """.ReplaceLineEndings("\n"),
            ReadText("Shelly.metadata.json"));
        Assert.Equal("Hall light", device.Channels[0].GetMetadata().GetString(MetadataKeys.NavigationTitle));
        Assert.Equal("includes the hall heater", GetProperty(device.Channels[0], nameof(MetadataTestChannel.Power)).GetMetadata().GetString("comment"));
        Assert.Null(device.GetMetadata());
    }

    [Fact]
    public async Task WhenAnotherEntryIsWritten_ThenAnUnchangedEntryKeepsItsInstance()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        WriteFile("Shelly.metadata.json", """{ "navTitle": "Shelly", "$subjects": { "Channels[0]": { "navTitle": "Hall light", "area": { "floor": 1 } } }, "$properties": { "Firmware": { "comment": "old" } } }""");
        var storage = await ConnectAsync();
        var device = Assert.IsType<MetadataTestDevice>(storage.Children["Shelly"]);
        var own = device.GetMetadata();
        var channel = device.Channels[0].GetMetadata();
        var firmware = GetProperty(device, nameof(MetadataTestDevice.Firmware)).GetMetadata();

        // Act
        await storage.SetMetadataAsync(device.Channels[1], null, Values("""{ "navTitle": "Stairs" }"""), CancellationToken.None);

        // Assert
        Assert.Equal("Stairs", device.Channels[1].GetMetadata().GetString(MetadataKeys.NavigationTitle));
        Assert.Same(own, device.GetMetadata());
        Assert.Same(channel, device.Channels[0].GetMetadata());
        Assert.Same(firmware, GetProperty(device, nameof(MetadataTestDevice.Firmware)).GetMetadata());
    }

    [Fact]
    public async Task WhenAnEntryWasWrittenInTheRouteNotation_ThenAWriteMergesItAndWritesThePathOfTheRegistry()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        WriteFile("Shelly.metadata.json", """{ "$subjects": { "Channels/1": { "navTitle": "Hall light", "area": "Hall" } } }""");
        var storage = await ConnectAsync();
        var device = Assert.IsType<MetadataTestDevice>(storage.Children["Shelly"]);

        // Act
        await storage.SetMetadataAsync(device.Channels[1], null, Values("""{ "navTitle": "Porch light" }"""), CancellationToken.None);

        // Assert
        Assert.Equal(
            "{\n  \"$subjects\": {\n    \"Channels[1]\": {\n      \"navTitle\": \"Porch light\",\n      \"area\": \"Hall\"\n    }\n  }\n}\n",
            ReadText("Shelly.metadata.json"));
    }

    [Fact]
    public async Task WhenAnEntryHasNoTarget_ThenItStaysInTheFile()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        WriteFile("Shelly.metadata.json", """{ "$subjects": { "Channels[5]": { "navTitle": "Later" } } }""");
        var storage = await ConnectAsync();
        var device = Assert.IsType<MetadataTestDevice>(storage.Children["Shelly"]);

        // Act
        await storage.SetMetadataAsync(device, null, Values("""{ "navTitle": "Shelly" }"""), CancellationToken.None);

        // Assert
        Assert.Contains("\"Channels[5]\"", ReadText("Shelly.metadata.json"));
        Assert.All(device.Channels, channel => Assert.Null(channel.GetMetadata()));
    }

    [Theory]
    [InlineData("Shelly/Channels[1]")]
    [InlineData("/Shelly/Channels[1]")]
    [InlineData(" //Shelly//Channels[1] ")]
    [InlineData("Shelly/Meters[Main]")]
    [InlineData("Shelly/Channel")]
    [InlineData("")]
    [InlineData(" / ")]
    public async Task WhenMetadataIsSetByPath_ThenThePathIsResolvedRelativeToTheStorage(string path)
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var device = Assert.IsType<MetadataTestDevice>(storage.Children["Shelly"]);
        var expected = path.Trim().TrimStart('/') switch
        {
            "" => (IInterceptorSubject)storage,
            "Shelly/Meters[Main]" => device.Meters["Main"],
            "Shelly/Channel" => device.Channel!,
            _ => device.Channels[1]
        };

        // Act
        await storage.SetMetadataAsync(path, null, Values("""{ "navTitle": "Porch" }"""), FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Equal("Porch", expected.GetMetadata().GetString(MetadataKeys.NavigationTitle));
    }

    [Fact]
    public async Task WhenThePermissionsDenyAll_ThenSetMetadataAndSetOrderAreRefused()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var before = storage.Children["Shelly"].GetMetadata()?.GetString(MetadataKeys.NavigationTitle);

        // Act & Assert
        var setMetadata = await Assert.ThrowsAsync<ArgumentException>(() =>
            storage.SetMetadataAsync("Shelly", null, Values("""{ "navTitle": "Porch" }"""), FixedPermissions.DenyAll, CancellationToken.None));
        var setOrder = await Assert.ThrowsAsync<ArgumentException>(() => storage.SetOrderAsync(["Shelly"], FixedPermissions.DenyAll, CancellationToken.None));
        Assert.Equal("No subject at 'Shelly' in this storage.", setMetadata.Message);
        Assert.Equal("The order of the children is not writable, as the metadata of the folder is not.", setOrder.Message);
        Assert.Equal(before, storage.Children["Shelly"].GetMetadata()?.GetString(MetadataKeys.NavigationTitle));
    }

    [Fact]
    public async Task WhenSetOrderNamesTheReadableChildren_ThenUnreadableChildrenKeepTheirSlots()
    {
        // Arrange
        WriteFile("a.md");
        WriteFile("hidden.md");
        WriteFile("b.md");
        WriteFile("c.md");
        WriteFile(".metadata.json", """{ "order": ["a.md", "hidden.md", "b.md", "c.md"] }""");
        var storage = await ConnectAsync();
        var hidden = storage.Children["hidden.md"];
        var permissions = new TestUserPermissions { NotReadable = [hidden] };

        // Act
        await storage.SetOrderAsync(["c.md", "a.md"], permissions, CancellationToken.None);

        // Assert
        Assert.Equal(["c.md", "hidden.md", "a.md", "b.md"], ChildOrdering.GetOrderedNames(storage));
    }

    [Fact]
    public async Task WhenSetMetadataGivesAnOrderOfTheReadableChildren_ThenUnreadableChildrenKeepTheirSlots()
    {
        // Arrange
        WriteFile("a.md");
        WriteFile("hidden.md");
        WriteFile("b.md");
        WriteFile("c.md");
        WriteFile(".metadata.json", """{ "order": ["a.md", "hidden.md", "b.md", "c.md"] }""");
        var storage = await ConnectAsync();
        var hidden = storage.Children["hidden.md"];
        var permissions = new TestUserPermissions { NotReadable = [hidden] };

        // Act
        await storage.SetMetadataAsync("", null, Values("""{ "order": ["c.md", "a.md"], "title": "Home" }"""), permissions, CancellationToken.None);

        // Assert
        Assert.Equal(["c.md", "hidden.md", "a.md", "b.md"], ChildOrdering.GetOrderedNames(storage));
        Assert.Equal("Home", storage.GetMetadata()?.GetString(MetadataKeys.Title));
    }

    [Fact]
    public async Task WhenTheCallerMayNotReadTheProperty_ThenSetMetadataRefusesItAsMissing()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var permissions = new TestUserPermissions
        {
            CannotRead = GetMembers(member => member.Name == nameof(MetadataTestDevice.Firmware))
        };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            storage.SetMetadataAsync("Shelly", nameof(MetadataTestDevice.Firmware), Values("""{ "notes": "x" }"""), permissions, CancellationToken.None));
        Assert.Equal(FluentStorageContainer.GetNoPropertyMessage(nameof(MetadataTestDevice.Firmware)), exception.Message);
    }

    [Fact]
    public async Task WhenTheStoreKeepsNoMetadataOfAShownSubject_ThenSetMetadataRefusesItBeforeTheWrite()
    {
        // Arrange
        WriteFile("Readme.md", "# Readme");
        var storage = await ConnectAsync();
        var permissions = new TestUserPermissions();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            storage.SetMetadataAsync("Readme.md", null, Values("""{ "navTitle": "Readme" }"""), permissions, CancellationToken.None));
        Assert.Equal(StorageMetadataStore.NoMetadataMessage, exception.Message);
        Assert.False(File.Exists(GetFullPath("Readme.metadata.json")));
    }

    [Fact]
    public async Task WhenTheCallerMayWriteTheMetadata_ThenSetMetadataWritesIt()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var permissions = new TestUserPermissions { CannotWriteMetadata = { (storage, null) } };

        // Act
        await storage.SetMetadataAsync("Shelly", null, Values("""{ "navTitle": "Porch" }"""), permissions, CancellationToken.None);
        var refused = await Assert.ThrowsAsync<ArgumentException>(() =>
            storage.SetMetadataAsync("", null, Values("""{ "title": "Home" }"""), permissions, CancellationToken.None));

        // Assert
        Assert.Equal("Porch", storage.Children["Shelly"].GetMetadata()?.GetString(MetadataKeys.NavigationTitle));
        Assert.Equal("Metadata of '' is not writable.", refused.Message);
    }

    [Theory]
    [InlineData("Shelly/Channels[9]")]
    [InlineData("Missing")]
    public async Task WhenNoSubjectIsAtThePath_ThenTheWriteIsRefused(string path)
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            storage.SetMetadataAsync(path, null, Values("""{ "navTitle": "Porch" }"""), FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.Equal(FluentStorageContainer.GetNoSubjectMessage(path), exception.Message);
    }

    [Theory]
    [InlineData(null, new[] { "Shelly", "Shelly/Channels[1]" })]
    [InlineData("Shelly", new[] { "Shelly", "Shelly/Channels[1]" })]
    [InlineData(" /Shelly/Channels[1] ", new[] { "Shelly/Channels[1]" })]
    [InlineData("Missing", new string[0])]
    public async Task WhenMetadataIsSearchedByPath_ThenThePathIsResolvedRelativeToTheStorage(string? path, string[] expectedPaths)
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        await storage.SetMetadataAsync("Shelly", null, Values("""{ "tags": ["floor-2"] }"""), FixedPermissions.Unrestricted, CancellationToken.None);
        await storage.SetMetadataAsync("Shelly/Channels[1]", null, Values("""{ "tags": ["floor-2"] }"""), FixedPermissions.Unrestricted, CancellationToken.None);

        // Act
        var matches = storage.SearchMetadata("floor-2", null, null, path, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal(expectedPaths, matches.Select(match => match.Path));
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData(KnownAttributes.Metadata)]
    public async Task WhenThePropertyIsNoPropertyOfTheSubject_ThenTheWriteIsRefused(string propertyName)
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var device = storage.Children["Shelly"];

        // Act & Assert
        var exception = await Assert.ThrowsAsync<StorageRefusedException>(() =>
            storage.SetMetadataAsync(device, propertyName, Values("""{ "comment": "x" }"""), CancellationToken.None));
        Assert.Contains($"'{propertyName}'", exception.Message);
        Assert.False(File.Exists(GetFullPath("Shelly.metadata.json")));
    }

    [Theory]
    [InlineData("A/B")]
    [InlineData("A\\B")]
    [InlineData("A[0]")]
    [InlineData("A'B")]
    public async Task WhenThePropertyNameHasACharacterOfAPath_ThenTheWriteIsRefused(string propertyName)
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var device = storage.Children["Shelly"];
        device.TryGetRegisteredSubject()!.AddProperty(propertyName, typeof(int), _ => 1, null);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<StorageRefusedException>(() =>
            storage.SetMetadataAsync(device, propertyName, Values("""{ "comment": "x" }"""), CancellationToken.None));
        Assert.Contains("cannot have metadata", exception.Message);
        Assert.False(File.Exists(GetFullPath("Shelly.metadata.json")));
    }

    [Fact]
    public async Task WhenThePropertyOfAFolderIsGiven_ThenTheWriteIsRefused()
    {
        // Arrange
        WriteFile("Docs/a.md");
        var storage = await ConnectAsync();
        var docs = storage.Children["Docs"];

        // Act & Assert
        await Assert.ThrowsAsync<StorageRefusedException>(() =>
            storage.SetMetadataAsync(docs, nameof(VirtualFolder.Children), Values("""{ "comment": "x" }"""), CancellationToken.None));
    }

    [Fact]
    public async Task WhenOrderIsSetForAStoredSubject_ThenItIsRefused()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<StorageRefusedException>(() =>
            storage.SetMetadataAsync(storage.Children["Shelly"], null, Values("""{ "order": ["a"] }"""), CancellationToken.None));
        Assert.Contains("only a folder or the root", exception.Message);
    }

    [Fact]
    public async Task WhenMetadataIsWritten_ThenNoOneElseCanSetItsValue()
    {
        // Arrange
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var device = storage.Children["Shelly"];

        // Act
        await storage.SetMetadataAsync(device, null, Values("""{ "navTitle": "Shelly" }"""), CancellationToken.None);
        await storage.SetMetadataAsync(device, nameof(MetadataTestDevice.Firmware), Values("""{ "comment": "x" }"""), CancellationToken.None);

        // Assert
        Assert.False(GetProperty(device, KnownAttributes.Metadata).HasSetter);
        Assert.False(GetProperty(device, $"{nameof(MetadataTestDevice.Firmware)}@{KnownAttributes.Metadata}").HasSetter);
    }

    [Fact]
    public async Task WhenAStoreIsAskedWhatItKeeps_ThenItKeepsItselfItsFoldersItsJsonSubjectsAndWhatIsInsideThem()
    {
        // Arrange
        WriteFile("Docs/Readme.md");
        WriteFile("Shelly.json", MetadataTestDevice.Serialize());
        var storage = await ConnectAsync();
        var device = Assert.IsType<MetadataTestDevice>(storage.Children["Shelly"]);
        var docs = Assert.IsType<VirtualFolder>(storage.Children["Docs"]);

        // Act & Assert
        Assert.True(storage.CanStoreMetadata(storage));
        Assert.True(storage.CanStoreMetadata(docs));
        Assert.True(storage.CanStoreMetadata(device));
        Assert.True(storage.CanStoreMetadata(device.Channels[1]));
        Assert.False(storage.CanStoreMetadata(docs.Children["Readme.md"]));
        Assert.Same(storage, device.Channels[1].FindMetadataStore());
    }

    [Fact]
    public async Task WhenASubjectIsFarInsideAStoredSubject_ThenTheStoreKeepsItsMetadata()
    {
        // Arrange
        WriteFile("Holder.json", MetadataTestHolder.Serialize("null"));
        var storage = await ConnectAsync();
        var holder = Assert.IsType<MetadataTestHolder>(storage.Children["Holder"]);
        var leaf = new MetadataTestHolder();
        var top = leaf;
        for (var depth = 0; depth < 300; depth++)
        {
            top = new MetadataTestHolder { Next = top };
        }

        holder.Next = top;

        // Act
        var canStore = storage.CanStoreMetadata(leaf);

        // Assert
        Assert.True(canStore);
    }

    [Fact]
    public async Task WhenSubjectsThatLeftAStoredSubjectStillReferenceEachOther_ThenTheStoreKeepsNoneOfTheirMetadata()
    {
        // Arrange
        WriteFile("Holder.json", MetadataTestHolder.Serialize("null"));
        var storage = await ConnectAsync();
        var holder = Assert.IsType<MetadataTestHolder>(storage.Children["Holder"]);
        var first = new MetadataTestHolder();
        var second = new MetadataTestHolder { Next = first };
        first.Next = second;
        holder.Next = first;
        holder.Next = null;

        // Act
        var canStore = storage.CanStoreMetadata(first);

        // Assert
        Assert.NotNull(first.TryGetRegisteredSubject());
        Assert.False(canStore);
    }

    [Theory]
    [InlineData("set", LoneSurrogateContent, "Pump")]
    [InlineData("order", LoneSurrogateContent, "Pump")]
    [InlineData("set", "not json", null)]
    [InlineData("order", "not json", null)]
    public async Task WhenTheFileCannotBeReadOrWrittenBack_ThenAWriteIsRefusedNamingTheFile(
        string call, string content, string? loadedNavigationTitle)
    {
        // Arrange
        WriteFile("a.md");
        WriteFile("b.md");
        WriteFile("Motor.json", SerializeMotor("Motor 1"));
        WriteFile("Motor.metadata.json", content);
        WriteFile(".metadata.json", content);
        var storage = await ConnectAsync();
        var motor = storage.Children["Motor"];
        Func<Task> act = call == "set"
            ? () => storage.SetMetadataAsync(motor, null, Values("""{ "icon": "Water" }"""), CancellationToken.None)
            : () => MetadataStoreExtensions.SetOrderAsync(storage, ["b.md"], CancellationToken.None);
        var path = call == "order" ? ".metadata.json" : "Motor.metadata.json";

        // Act
        var exception = await Assert.ThrowsAsync<StorageRefusedException>(act);

        // Assert
        Assert.Contains($"'{path}' could not be read", exception.Message);
        Assert.Equal(loadedNavigationTitle, motor.GetMetadata().GetString(MetadataKeys.NavigationTitle));
        Assert.Equal(content, File.ReadAllText(GetFullPath(path)));
    }

    [Fact]
    public async Task WhenSubjectIsReplacedByAnotherType_ThenTheNewSubjectHasTheMetadataBesideItsFileAndTheOldOneIsRefused()
    {
        // Arrange
        WriteFile("Motor.json", SerializeMotor("Motor 1"));
        WriteFile("Motor.metadata.json", """{ "navTitle": "Pump" }""");
        var storage = await ConnectAsync();
        var oldMotor = storage.Children["Motor"];
        WriteFile("Motor.json", MetadataTestDevice.Serialize());

        // Act
        await storage.ReconcileAsync(Named("Motor.json"));

        // Assert
        var replaced = Assert.IsType<MetadataTestDevice>(storage.Children["Motor"]);
        Assert.Equal("Pump", replaced.GetMetadata().GetString(MetadataKeys.NavigationTitle));
        await Assert.ThrowsAsync<StorageRefusedException>(() =>
            storage.SetMetadataAsync(oldMotor, null, Values("""{ "navTitle": "Old" }"""), CancellationToken.None));
        Assert.Equal("Pump", ReadMetadataFile("Motor.metadata.json").Own.GetString(MetadataKeys.NavigationTitle));
    }

    [Fact]
    public async Task WhenAFolderIsDeletedAndCreatedAgain_ThenTheDeletedFolderWritesNothing()
    {
        // Arrange
        WriteFile("Docs/a.md");
        var storage = await ConnectAsync();
        var deletedFolder = Assert.IsType<VirtualFolder>(storage.Children["Docs"]);
        Directory.Delete(GetFullPath("Docs"), recursive: true);
        await storage.ReconcileAsync();
        WriteFile("Docs/b.md");
        await storage.ReconcileAsync();

        // Act
        var exception = await Assert.ThrowsAsync<StorageRefusedException>(() =>
            storage.SetMetadataAsync(deletedFolder, null, Values("""{ "title": "Old" }"""), CancellationToken.None));

        // Assert
        Assert.NotSame(deletedFolder, storage.Children["Docs"]);
        Assert.Contains("no longer", exception.Message);
        Assert.False(File.Exists(GetFullPath("Docs/.metadata.json")));
    }

    [Fact]
    public async Task WhenAStorageIsTheJsonFileOfAnotherOne_ThenItKeepsAllItsMetadataInItsOwnRootFile()
    {
        // Arrange
        var nestedDirectory = CreateTemporaryDirectory();
        File.WriteAllText(Path.Combine(nestedDirectory.FullName, "a.md"), "a");
        File.WriteAllText(Path.Combine(nestedDirectory.FullName, "b.md"), "b");
        WriteFile("Nested.json", SerializeStorage(nestedDirectory.FullName));
        var storage = await ConnectAsync();
        var nested = Assert.IsType<FluentStorageContainer>(storage.Children["Nested"]);
        await nested.ConnectAsync(CancellationToken.None);
        try
        {
            // Act
            await nested.FindMetadataStore()!.SetMetadataAsync(nested, null, Values("""{ "navTitle": "Archive" }"""), CancellationToken.None);
            await MetadataStoreExtensions.SetOrderAsync(nested, ["b.md"], CancellationToken.None);
            WriteFile("Nested.metadata.json", """{ "navTitle": "Changed" }""");
            await storage.ReconcileAsync(Named("Nested.metadata.json"));

            // Assert
            Assert.Same(nested, nested.FindMetadataStore());
            Assert.False(storage.CanStoreMetadata(nested));
            await Assert.ThrowsAsync<StorageRefusedException>(() =>
                storage.SetMetadataAsync(nested, null, Values("""{ "navTitle": "Other" }"""), CancellationToken.None));
            Assert.Equal("Archive", nested.GetMetadata().GetString(MetadataKeys.NavigationTitle));
            Assert.Equal(["b.md", "a.md"], nested.ChildOrder.ToArray());
            var ownFile = File.ReadAllText(Path.Combine(nestedDirectory.FullName, ".metadata.json"));
            Assert.Contains("\"Archive\"", ownFile);
            Assert.Contains("\"b.md\"", ownFile);
            Assert.False(File.Exists(GetFullPath(".metadata.json")));
        }
        finally
        {
            nested.Dispose();
        }
    }

    [Fact]
    public async Task WhenAStorageIsHeldInAPropertyOfAStoredSubject_ThenItKeepsItsOwnMetadataWhenTheOuterSidecarChanges()
    {
        // Arrange
        var nestedDirectory = CreateTemporaryDirectory();
        File.WriteAllText(Path.Combine(nestedDirectory.FullName, "a.md"), "a");
        WriteFile("Holder.json", MetadataTestHolder.Serialize(SerializeStorage(nestedDirectory.FullName)));
        WriteFile("Holder.metadata.json", """{ "$properties": { "Content": { "comment": "old" } } }""");
        var storage = await ConnectAsync();
        var holder = Assert.IsType<MetadataTestHolder>(storage.Children["Holder"]);
        var nested = Assert.IsType<FluentStorageContainer>(holder.Content);
        await nested.ConnectAsync(CancellationToken.None);
        try
        {
            await nested.SetMetadataAsync(nested, null, Values("""{ "navTitle": "Archive" }"""), CancellationToken.None);
            WriteFile("Holder.metadata.json", """{ "$properties": { "Content": { "comment": "new" } } }""");

            // Act
            await storage.ReconcileAsync(Named("Holder.metadata.json"));

            // Assert
            Assert.Equal("new", GetProperty(holder, nameof(MetadataTestHolder.Content)).GetMetadata().GetString("comment"));
            Assert.Equal("Archive", nested.GetMetadata().GetString(MetadataKeys.NavigationTitle));
        }
        finally
        {
            nested.Dispose();
        }
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../Content")]
    public async Task WhenThePathOfANestedStorageLeadsAboveIt_ThenNoSubjectIsFound(string path)
    {
        // Arrange
        var nestedDirectory = CreateTemporaryDirectory();
        File.WriteAllText(Path.Combine(nestedDirectory.FullName, "a.md"), "a");
        WriteFile("Holder.json", MetadataTestHolder.Serialize(SerializeStorage(nestedDirectory.FullName)));
        var storage = await ConnectAsync();
        var holder = Assert.IsType<MetadataTestHolder>(storage.Children["Holder"]);
        var nested = Assert.IsType<FluentStorageContainer>(holder.Content);
        await nested.ConnectAsync(CancellationToken.None);
        try
        {
            // Act & Assert
            var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
                nested.SetMetadataAsync(path, null, Values("""{ "navTitle": "Archive" }"""), FixedPermissions.Unrestricted, CancellationToken.None));
            Assert.Equal(FluentStorageContainer.GetNoSubjectMessage(path), exception.Message);
            Assert.Null(holder.GetMetadata());
            Assert.Null(nested.GetMetadata());
        }
        finally
        {
            nested.Dispose();
        }
    }

    [Fact]
    public async Task WhenANestedStorageIsRemovedFromTheOuterStorage_ThenItsMetadataIsNoLongerWritten()
    {
        // Arrange
        var nestedDirectory = CreateTemporaryDirectory();
        File.WriteAllText(Path.Combine(nestedDirectory.FullName, "a.md"), "a");
        WriteFile("Nested.json", SerializeStorage(nestedDirectory.FullName));
        var storage = await ConnectAsync();
        var nested = Assert.IsType<FluentStorageContainer>(storage.Children["Nested"]);
        await nested.ConnectAsync(CancellationToken.None);
        try
        {
            File.Delete(GetFullPath("Nested.json"));
            await storage.ReconcileAsync(Named("Nested.json"));

            // Act
            var exception = await Assert.ThrowsAsync<StorageRefusedException>(() =>
                storage.SetMetadataAsync(nested, null, Values("""{ "navTitle": "Archive" }"""), CancellationToken.None));

            // Assert
            Assert.False(storage.Children.ContainsKey("Nested"));
            Assert.Contains("Only a storage", exception.Message);
            Assert.False(File.Exists(GetFullPath("Nested.metadata.json")));
        }
        finally
        {
            nested.Dispose();
        }
    }

    [Fact]
    public async Task WhenHistoryLooksAtAStoredSubject_ThenItSkipsItsMetadata()
    {
        // Arrange
        WriteFile("Motor.json", SerializeMotor("Motor 1"));
        WriteFile("Motor.metadata.json", """{ "navTitle": "Pump", "$properties": { "CurrentSpeed": { "comment": "x" } } }""");
        var storage = await ConnectAsync();
        var motor = storage.Children["Motor"];
        var metadata = GetProperty(motor, KnownAttributes.Metadata);
        var attribute = GetProperty(motor, $"{nameof(Samples.Motor.CurrentSpeed)}@{KnownAttributes.Metadata}");

        // Act & Assert
        Assert.False(metadata.HasHistory());
        Assert.False(attribute.HasHistory());
    }
}
