using HomeBlaze.Components;
using HomeBlaze.Samples;
using HomeBlaze.Storage.Files;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// Tests for files of a loaded type that hold a subject of a type that is not loaded: it is applied once its type
/// is loaded. See <see cref="FluentStorageContainerKeptValueTests"/> for saves until then.
/// </summary>
public class FluentStorageContainerMissingTypeTests : StorageTestBase
{
    private const string MotorType = "HomeBlaze.Samples.Motor";

    private static readonly string NestingType = typeof(NestingDevice).FullName!;
    private static readonly string RecoveringType = typeof(RecoveringDevice).FullName!;

    private static readonly string NestedMotorJson = $$"""
        { "$type": "{{NestingType}}", "name": "Belt", "child": { "$type": "{{MotorType}}", "name": "Nested" } }
        """;

    [Fact]
    public async Task WhenGridHoldsASubjectOfAMissingTypeAndIsSaved_ThenTheFileKeepsItAndTheGridShowsItOnceTheTypeIsAdded()
    {
        // Arrange
        WriteFile("Grid.json", $$"""
            {
              "$type": "{{typeof(GridLayout).FullName}}",
              "columns": 2,
              "cells": [{ "child": { "$type": "{{MotorType}}", "name": "Nested" } }]
            }
            """);
        var storage = await ConnectWithTypesAsync(typeof(GridLayout), typeof(GridCell));
        var grid = Assert.IsType<GridLayout>(storage.Children["Grid"]);
        grid.Columns = 3;

        // Act
        await storage.WriteConfigurationAsync(grid, CancellationToken.None);
        var saved = ReadJson("Grid.json");
        AddMotorType();
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        Assert.Equal(3, saved.GetProperty("columns").GetInt32());
        Assert.Equal("Nested", saved.GetProperty("cells")[0].GetProperty("child").GetProperty("name").GetString());
        Assert.Same(grid, storage.Children["Grid"]);
        Assert.Equal(3, grid.Columns);
        Assert.Equal("Nested", Assert.IsType<Motor>(Assert.Single(grid.Cells).Child).Name);
    }

    [Fact]
    public async Task WhenTypesAreAdded_ThenOnlyASubjectWhoseSkippedValueCanBeReadNowIsConfiguredAgain()
    {
        // Arrange
        WriteFile("BadValue.json", $$"""{ "$type": "{{NestingType}}", "channel": "three" }""");
        WriteFile("StillMissing.json", $$"""{ "$type": "{{NestingType}}", "child": { "$type": "MyCompany.Sensor" } }""");
        WriteFile("Upgraded.json", NestedMotorJson);
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));

        // Act
        AddMotorType();
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        Assert.Equal(0, ((NestingDevice)storage.Children["BadValue"]).ApplyCount);
        Assert.Equal(0, ((NestingDevice)storage.Children["StillMissing"]).ApplyCount);
        Assert.IsType<Motor>(((NestingDevice)storage.Children["Upgraded"]).Child);
    }

    // A constructor that throws, a setter that throws, a bad value inside and a type that is not the first key.
    [Theory]
    [InlineData("""{ "$type": "HomeBlaze.Storage.Tests.RecoveringDevice", "name": "Kept" }""")]
    [InlineData("""{ "$type": "HomeBlaze.Samples.Motor", "name": "Rejected" }""")]
    [InlineData("""{ "$type": "HomeBlaze.Samples.Motor", "targetSpeed": "fast" }""")]
    [InlineData("""{ "name": "Kept", "$type": "HomeBlaze.Samples.Motor" }""")]
    public async Task WhenTheTypeIsAddedAndItsValueStillCannotBeApplied_ThenASaveKeepsTheValue(string childJson)
    {
        // Arrange
        RecoveringDevice.Failure = new InvalidOperationException("The port is in use.");
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "child": {{childJson}} }""");
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        TypeProvider!.AddTypes([typeof(Motor), typeof(RecoveringDevice)]);
        await storage.UpgradeAsync(storage.Connection);
        device.Name = "Changed";

        // Act
        await storage.WriteConfigurationAsync(device, CancellationToken.None);

        // Assert
        var saved = ReadJson("Device.json");
        Assert.Null(device.Child);
        Assert.Equal("Changed", saved.GetProperty("name").GetString());
        Assert.Equal(childJson, saved.GetProperty("child").GetRawText());
    }

    [Fact]
    public async Task WhenAConstructorThrewAndTypesAreAddedAgain_ThenTheValueIsAppliedThen()
    {
        // Arrange
        RecoveringDevice.Failure = new InvalidOperationException("The port is in use.");
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "child": { "$type": "{{RecoveringType}}", "name": "Kept" } }""");
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        TypeProvider!.AddTypes([typeof(RecoveringDevice)]);
        await storage.UpgradeAsync(storage.Connection);
        Assert.Null(device.Child);
        RecoveringDevice.Failure = null;

        // Act
        AddMotorType();
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        Assert.Equal("Kept", Assert.IsType<RecoveringDevice>(device.Child).Name);
        Assert.Equal(1, device.ApplyCount);
    }

    [Fact]
    public async Task WhenAConstructorThrewAndACellIsAddedToTheEmptyGrid_ThenTheSaveIsRefusedUntilTheValueIsApplied()
    {
        // Arrange
        RecoveringDevice.Failure = new InvalidOperationException("The port is in use.");
        var json = $$"""
            { "$type": "{{typeof(GridLayout).FullName}}", "cells": [{ "child": { "$type": "{{RecoveringType}}", "name": "Kept" } }, { "child": { "$type": "{{NestingType}}" } }] }
            """;
        WriteFile("Grid.json", json);
        var storage = await ConnectWithTypesAsync(typeof(GridLayout), typeof(GridCell), typeof(NestingDevice));
        var grid = Assert.IsType<GridLayout>(storage.Children["Grid"]);
        TypeProvider!.AddTypes([typeof(RecoveringDevice)]);
        await storage.UpgradeAsync(storage.Connection);
        grid.Cells = [new GridCell { Child = new NestingDevice { Name = "New" } }];

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => storage.WriteConfigurationAsync(grid, CancellationToken.None));
        var saved = File.ReadAllText(GetFullPath("Grid.json"));
        RecoveringDevice.Failure = null;
        AddMotorType();
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        Assert.StartsWith(
            "Nothing was saved: 'cells' was changed, but the file has a value for it that could not be created (The port is in use.)", exception.Message);
        Assert.Equal(json, saved);
        Assert.Equal(["Kept", null], grid.Cells.Select(cell => (cell.Child as RecoveringDevice)?.Name));
    }

    [Fact]
    public async Task WhenAMissingTypeIsAdded_ThenUnsavedChangesAndTheSubjectsOfOtherPropertiesAreKept()
    {
        // Arrange
        WriteFile("Device.json", $$"""
            {
              "$type": "{{NestingType}}",
              "name": "Belt",
              "child": { "$type": "{{MotorType}}", "name": "Nested" },
              "otherChild": { "$type": "{{NestingType}}" }
            }
            """);
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        var otherChild = device.OtherChild;
        device.Name = "Unsaved";

        // Act
        AddMotorType();
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        Assert.Equal("Nested", Assert.IsType<Motor>(device.Child).Name);
        Assert.Equal("Unsaved", device.Name);
        Assert.NotNull(otherChild);
        Assert.Same(otherChild, device.OtherChild);
    }

    [Fact]
    public async Task WhenASaveWasRefusedAndTheMissingTypeIsAdded_ThenTheFileReplacesOnlyTheChangeOfItsProperty()
    {
        // Arrange
        WriteFile("Device.json", NestedMotorJson);
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        device.Name = "Unsaved";
        device.Child = new NestingDevice();
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.WriteConfigurationAsync(device, CancellationToken.None));

        // Act
        AddMotorType();
        await storage.UpgradeAsync(storage.Connection);
        await storage.WriteConfigurationAsync(device, CancellationToken.None);

        // Assert
        var saved = ReadJson("Device.json");
        Assert.Equal("Unsaved", saved.GetProperty("name").GetString());
        Assert.Equal("Nested", saved.GetProperty("child").GetProperty("name").GetString());
    }

    [Fact]
    public async Task WhenTheFileWasEditedBeforeTheMissingTypeIsAdded_ThenTheEditIsAppliedAsAWhole()
    {
        // Arrange
        WriteFile("Device.json", NestedMotorJson);
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        WriteFile("Device.json", NestedMotorJson.Replace("Belt", "Edited").Replace("Nested", "Edited child"));

        // Act
        AddMotorType();
        await storage.UpgradeAsync(storage.Connection);
        await storage.ReconcileAsync(Named());

        // Assert
        Assert.Equal("Edited", device.Name);
        Assert.Equal("Edited child", Assert.IsType<Motor>(device.Child).Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenAFileCannotBeReadWhenItsTypeIsAddedAndAtTheFirstRetry_ThenAnotherRetryAppliesIt(bool isPlaceholder)
    {
        // Arrange: without a periodic pass, so that only the retry of the upgrade starts one.
        WriteFile("Device.json", NestedMotorJson);
        var timeProvider = new ManualTimeProvider();
        PausableStore? client = null;
        var storage = CreateStorage(
            configure: container =>
            {
                container.TimeProvider = timeProvider;
                container.ReconcileIntervalSeconds = 0;
                container.ClientDecorator = inner => client = new PausableStore(inner);
            },
            withSampleTypes: false);
        TypeProvider!.AddTypes(isPlaceholder ? [typeof(Motor)] : [typeof(NestingDevice)]);
        await storage.ConnectAsync(CancellationToken.None);

        // Twice, so that the first retry fails as well.
        client!.RunBeforeOpenRead(1, () =>
        {
            client.RunBeforeOpenRead(1, () => throw new IOException("The file is in use."));
            throw new IOException("The file is in use.");
        });

        // Act
        TypeProvider!.AddTypes(isPlaceholder ? [typeof(NestingDevice)] : [typeof(Motor)]);

        // Assert
        await WaitWhileClockRunsAsync(timeProvider, () => storage.Children["Device"] is NestingDevice { Child: Motor });
    }

    [Fact]
    public async Task WhenAFileWithAValueOfAMissingTypeIsMoved_ThenItIsAppliedOnceTheTypeIsAdded()
    {
        // Arrange
        WriteFile("Device.json", NestedMotorJson);
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        Directory.CreateDirectory(GetFullPath("Folder"));
        File.Move(GetFullPath("Device.json"), GetFullPath("Folder/Device.json"));
        await storage.ReconcileAsync(Named());
        Assert.Same(device, ((VirtualFolder)storage.Children["Folder"]).Children["Device"]);

        // Act
        AddMotorType();
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        Assert.Equal("Nested", Assert.IsType<Motor>(device.Child).Name);
    }

    [Fact]
    public async Task WhenADictionaryHoldsASubjectOfAMissingType_ThenItIsAppliedOnceTheTypeIsAdded()
    {
        // Arrange
        WriteFile("Device.json", $$"""
            { "$type": "{{NestingType}}", "items": { "first": { "$type": "{{NestingType}}" }, "second": { "$type": "{{MotorType}}" } } }
            """);
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);

        // Act
        AddMotorType();
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        Assert.IsType<Motor>(device.Items!["second"]);
    }

    [Fact]
    public async Task WhenAPluginSubjectNestsATypeOfAnotherPlugin_ThenItIsCompleteOnceBothTypesAreAdded()
    {
        // Arrange
        WriteFile("Device.json", NestedMotorJson);
        var storage = await ConnectWithTypesAsync();
        Assert.IsType<UnknownSubject>(storage.Children["Device"]);

        // Act
        TypeProvider!.AddTypes([typeof(NestingDevice)]);
        await storage.UpgradeAsync(storage.Connection);
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        Assert.Null(device.Child);
        await storage.WriteConfigurationAsync(device, CancellationToken.None);
        AddMotorType();
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        Assert.Same(device, storage.Children["Device"]);
        Assert.Equal("Nested", Assert.IsType<Motor>(device.Child).Name);
    }

    [Fact]
    public async Task WhenASubjectOfAMissingTypeHasAPlaintextSecret_ThenItIsMovedToTheSecretStoreOnceTheTypeIsAdded()
    {
        // Arrange
        SecretsPath = Path.Combine(CreateTemporaryDirectory().FullName, "Secrets.json");
        WriteFile("Device.json", $$"""
            { "$type": "{{NestingType}}", "child": { "$type": "{{typeof(EmbeddedSecretDevice).FullName}}", "password": "s3cr3t" } }
            """);
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));

        // Act
        TypeProvider!.AddTypes([typeof(EmbeddedSecretDevice)]);
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        Assert.Equal("s3cr3t", Assert.IsType<EmbeddedSecretDevice>(device.Child).Password);
        Assert.StartsWith("$secret:", ReadJson("Device.json").GetProperty("child").GetProperty("password").GetString());
    }

    [Fact]
    public async Task WhenABlockHasAValueOfAMissingType_ThenTheBlockAppearsOnceTheTypeIsAdded()
    {
        // Arrange
        WriteFile("Page.md", $":: {NestingType}#device\n```json\n{{ \"Child\": {{ \"$type\": \"{MotorType}\", \"Name\": \"Nested\" }} }}\n```\n::\n");
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var page = Assert.IsType<MarkdownFile>(storage.Children["Page.md"]);
        Assert.DoesNotContain(page.Children.Values, subject => subject is NestingDevice);

        // Act
        AddMotorType();
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        var device = Assert.Single(page.Children.Values.OfType<NestingDevice>());
        Assert.Equal("Nested", Assert.IsType<Motor>(device.Child).Name);
    }

    [Fact]
    public async Task WhenTheTypeOfAFileExtensionIsAdded_ThenTheFileBecomesItsSubject()
    {
        // Arrange
        WriteFile("Recipe.gated", "content");
        WriteFile("Notes.other", "content");
        var storage = await ConnectWithTypesAsync();
        Assert.IsType<GenericFile>(storage.Children["Recipe.gated"]);
        var other = Assert.IsType<GenericFile>(storage.Children["Notes.other"]);

        // Act
        TypeProvider!.AddTypes([typeof(GatedFile)]);
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        Assert.Equal("content", Assert.IsType<GatedFile>(storage.Children["Recipe.gated"]).Content);
        Assert.Same(other, storage.Children["Notes.other"]);
    }

    private void AddMotorType() => TypeProvider!.AddTypes([typeof(Motor)]);
}
