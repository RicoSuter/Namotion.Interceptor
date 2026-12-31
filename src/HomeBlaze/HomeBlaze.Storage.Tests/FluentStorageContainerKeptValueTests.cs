using HomeBlaze.Components;
using HomeBlaze.Storage.Files;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// Tests that a save keeps what a subject could not take from its file: a value of a type that is not loaded, of a subject
/// whose constructor throws and of a setter that rejects it. See <see cref="FluentStorageContainerConfigurationIssueTests"/>
/// for values that do not convert.
/// </summary>
public class FluentStorageContainerKeptValueTests : StorageTestBase
{
    private const string MotorType = "HomeBlaze.Samples.Motor";

    private static readonly string NestingType = typeof(NestingDevice).FullName!;
    private static readonly string RecoveringType = typeof(RecoveringDevice).FullName!;

    private static readonly string NestedMotorJson = $$"""
        { "$type": "{{NestingType}}", "name": "Belt", "child": { "$type": "{{MotorType}}", "name": "Nested" } }
        """;

    [Fact]
    public async Task WhenGridHoldsASubjectOfAMissingTypeAndIsSaved_ThenTheFileKeepsIt()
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

        // Assert
        var saved = ReadJson("Grid.json");
        Assert.Equal(3, saved.GetProperty("columns").GetInt32());
        Assert.Equal("Nested", saved.GetProperty("cells")[0].GetProperty("child").GetProperty("name").GetString());
    }

    [Fact]
    public async Task WhenARejectedValueWasKeptByASaveAndHomeBlazeRestarts_ThenTheSubjectIsStillCreatedAndTheFileKeepsTheValue()
    {
        // Arrange
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "child": { "$type": "{{NestingType}}", "name": "Valid" } }""");
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "child": { "$type": "{{NestingType}}", "name": "{{NestingDevice.RejectedName}}" } }""");
        await storage.ReconcileAsync(Named("Device.json"));
        device.Name = "Changed";
        await storage.WriteConfigurationAsync(device, CancellationToken.None);

        // Act
        var restartedStorage = await ConnectWithTypesAsync(typeof(NestingDevice));

        // Assert
        var restartedDevice = Assert.IsType<NestingDevice>(restartedStorage.Children["Device"]);
        Assert.Equal("Changed", restartedDevice.Name);
        await restartedStorage.WriteConfigurationAsync(restartedDevice, CancellationToken.None);
        Assert.Equal(NestingDevice.RejectedName, ReadJson("Device.json").GetProperty("child").GetProperty("name").GetString());
    }

    [Fact]
    public async Task WhenANestedConstructorThrowsAtTheStart_ThenTheOuterSubjectIsStillCreatedAndTheFileKeepsTheValue()
    {
        // Arrange
        RecoveringDevice.Failure = new InvalidOperationException("The port is in use.");
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "child": { "$type": "{{RecoveringType}}", "name": "Kept" } }""");

        // Act
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice), typeof(RecoveringDevice));

        // Assert
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        device.Name = "Changed";
        await storage.WriteConfigurationAsync(device, CancellationToken.None);
        Assert.Equal("Kept", ReadJson("Device.json").GetProperty("child").GetProperty("name").GetString());
    }

    [Fact]
    public async Task WhenThePropertyOfAMissingTypeWasChanged_ThenTheSaveIsRefusedAndTheFileIsUnchanged()
    {
        // Arrange
        WriteFile("Device.json", NestedMotorJson);
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        device.Child = new NestingDevice { Name = "New" };

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => storage.WriteConfigurationAsync(device, CancellationToken.None));

        // Assert
        Assert.StartsWith(
            "Nothing was saved: 'child' was changed, but the file has a value for it that needs types which are not available (HomeBlaze.Samples.Motor)",
            exception.Message);
        Assert.Contains("Undo the change of 'child'", exception.Message);
        Assert.Equal(NestedMotorJson, File.ReadAllText(GetFullPath("Device.json")));
    }

    // Both ways, because the properties are set in no particular order.
    [Theory]
    [InlineData("child", "otherChild")]
    [InlineData("otherChild", "child")]
    public async Task WhenAReloadLeavesAValueOfAMissingTypeAndRejectsAnother_ThenASaveKeepsTheValueOfTheMissingType(
        string missingName, string rejectedName)
    {
        // Arrange
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "{{missingName}}": { "$type": "{{NestingType}}", "name": "Old" } }""");
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        WriteFile("Device.json", $$"""
            {
              "$type": "{{NestingType}}",
              "{{missingName}}": { "$type": "{{MotorType}}" },
              "{{rejectedName}}": { "$type": "{{NestingType}}", "name": "{{NestingDevice.RejectedName}}" }
            }
            """);
        await storage.ReconcileAsync(Named("Device.json"));
        device.Name = "Changed";

        // Act
        await storage.WriteConfigurationAsync(device, CancellationToken.None);

        // Assert
        var saved = ReadJson("Device.json");
        Assert.Equal("Changed", saved.GetProperty("name").GetString());
        Assert.Equal(MotorType, saved.GetProperty(missingName).GetProperty("$type").GetString());
    }

    // Both ways, because the properties are set in no particular order.
    [Theory]
    [InlineData("child", "otherChild")]
    [InlineData("otherChild", "child")]
    public async Task WhenAReloadHasAValueOfAMissingTypeAndAConstructorThatThrows_ThenASaveKeepsBoth(string missingName, string throwingName)
    {
        // Arrange
        RecoveringDevice.Failure = new InvalidOperationException("The port is in use.");
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}" }""");
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice), typeof(RecoveringDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        WriteFile("Device.json", $$"""
            { "$type": "{{NestingType}}", "{{missingName}}": { "$type": "{{MotorType}}" }, "{{throwingName}}": { "$type": "{{RecoveringType}}" } }
            """);
        await storage.ReconcileAsync(Named("Device.json"));
        device.Name = "Changed";

        // Act
        await storage.WriteConfigurationAsync(device, CancellationToken.None);

        // Assert
        var saved = ReadJson("Device.json");
        Assert.Equal("Changed", saved.GetProperty("name").GetString());
        Assert.Equal(MotorType, saved.GetProperty(missingName).GetProperty("$type").GetString());
        Assert.Equal(RecoveringType, saved.GetProperty(throwingName).GetProperty("$type").GetString());
    }

    // Also an exception that the JSON reader throws itself for a value that it does not support.
    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(PlatformNotSupportedException))]
    public async Task WhenAWidgetWhoseConstructorThrowsIsAddedByHandAndAnotherCellSaves_ThenTheSaveIsRefusedAndTheWidgetStaysInTheFile(Type exceptionType)
    {
        // Arrange
        RecoveringDevice.Failure = (Exception)Activator.CreateInstance(exceptionType, "The port is in use.")!;
        var liveCell = $$"""{ "child": { "$type": "{{NestingType}}", "name": "Live" } }""";
        WriteFile("Grid.json", $$"""{ "$type": "{{typeof(GridLayout).FullName}}", "cells": [{{liveCell}}] }""");
        var storage = await ConnectWithTypesAsync(typeof(GridLayout), typeof(GridCell), typeof(NestingDevice), typeof(RecoveringDevice));
        var grid = Assert.IsType<GridLayout>(storage.Children["Grid"]);
        var device = Assert.IsType<NestingDevice>(Assert.Single(grid.Cells).Child);
        var edited = $$"""{ "$type": "{{typeof(GridLayout).FullName}}", "cells": [{{liveCell}}, { "child": { "$type": "{{RecoveringType}}" } }] }""";
        WriteFile("Grid.json", edited);
        await storage.ReconcileAsync(Named("Grid.json"));
        device.Name = "Renewed";

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => storage.WriteConfigurationAsync(device, CancellationToken.None));

        // Assert
        Assert.Contains("'cells' was changed, but the file has a value for it that could not be created (The port is in use.", exception.Message);
        Assert.Equal(edited, File.ReadAllText(GetFullPath("Grid.json")));
        Assert.Same(device, Assert.Single(grid.Cells).Child);
    }

    [Fact]
    public async Task WhenAnEditHasAValueThatThrows_ThenTheRestIsAppliedAndEverySkippedValueIsLogged()
    {
        // Arrange
        RecoveringDevice.Failure = new InvalidOperationException("The port is in use.");
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "name": "Belt" }""");
        var logger = new RecordingLogger<FluentStorageContainer>();
        var storage = await ConnectWithTypesAsync(logger, typeof(NestingDevice), typeof(RecoveringDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        WriteFile("Device.json", $$"""
            { "$type": "{{NestingType}}", "name": "Edited", "channel": "three", "child": { "$type": "{{RecoveringType}}" }, "otherChild": { "$type": "{{MotorType}}" } }
            """);

        // Act
        await storage.ReconcileAsync(Named("Device.json"));

        // Assert
        Assert.Equal("Edited", device.Name);
        Assert.Equal(1, device.ApplyCount);
        var messages = string.Concat(logger.Entries.Select(entry => entry.Message));
        Assert.Contains("'channel'", messages);
        Assert.Contains("The port is in use.", messages);
        Assert.Contains(MotorType, messages);
    }

    [Fact]
    public async Task WhenTheFileIsReadAgainAfterARefusedSave_ThenTheSaveIsStillRefused()
    {
        // Arrange
        WriteFile("Device.json", NestedMotorJson);
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        device.Child = new NestingDevice();
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.WriteConfigurationAsync(device, CancellationToken.None));
        WriteFile("Device.json", NestedMotorJson.Replace("Belt", "Edited"));

        // Act
        await storage.ReconcileAsync(Named("Device.json"));

        // Assert
        Assert.Equal("Edited", device.Name);
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.WriteConfigurationAsync(device, CancellationToken.None));
        Assert.Equal("Nested", ReadJson("Device.json").GetProperty("child").GetProperty("name").GetString());
    }

    // Both ways, because the properties are set in no particular order.
    [Theory]
    [InlineData("child")]
    [InlineData("otherChild")]
    public async Task WhenAnotherPropertyFillsTheOneOfAMissingType_ThenTheSubjectCanBeSaved(string missingName)
    {
        // Arrange
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "preset": "Default", "{{missingName}}": { "$type": "{{MotorType}}" } }""");
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);

        // Act
        await storage.WriteConfigurationAsync(device, CancellationToken.None);

        // Assert
        Assert.Equal(MotorType, ReadJson("Device.json").GetProperty(missingName).GetProperty("$type").GetString());
    }

    // Both ways, because the properties are set in no particular order.
    [Theory]
    [InlineData("child")]
    [InlineData("otherChild")]
    public async Task WhenAnEditFillsThePropertyOfAMissingTypeThroughAnother_ThenTheSubjectCanStillBeSaved(string missingName)
    {
        // Arrange
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "{{missingName}}": { "$type": "{{MotorType}}" } }""");
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "preset": "Default", "{{missingName}}": { "$type": "{{MotorType}}" } }""");
        await storage.ReconcileAsync(Named("Device.json"));

        // Act
        await storage.WriteConfigurationAsync(device, CancellationToken.None);

        // Assert
        Assert.Equal(MotorType, ReadJson("Device.json").GetProperty(missingName).GetProperty("$type").GetString());
    }

    [Fact]
    public async Task WhenAFileWithAValueOfAMissingTypeIsMoved_ThenASaveKeepsTheValue()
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
        await storage.WriteConfigurationAsync(device, CancellationToken.None);

        // Assert
        Assert.Equal("Nested", ReadJson("Folder/Device.json").GetProperty("child").GetProperty("name").GetString());
    }

    [Fact]
    public async Task WhenADictionaryHoldsASubjectOfAMissingType_ThenItIsKeptAndGuardedLikeAPropertyWithASubject()
    {
        // Arrange
        WriteFile("Device.json", $$"""
            { "$type": "{{NestingType}}", "items": { "first": { "$type": "{{NestingType}}" }, "second": { "$type": "{{MotorType}}" } } }
            """);
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        device.Items = new Dictionary<string, IInterceptorSubject> { ["new"] = new NestingDevice() };

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => storage.WriteConfigurationAsync(device, CancellationToken.None));
        device.Items = null;
        await storage.WriteConfigurationAsync(device, CancellationToken.None);

        // Assert
        Assert.Contains(MotorType, exception.Message);
        Assert.Equal(MotorType, ReadJson("Device.json").GetProperty("items").GetProperty("second").GetProperty("$type").GetString());
    }

    [Fact]
    public async Task WhenAKeptValueIsComparedOnASave_ThenNoSecretOfTheCurrentValueIsStored()
    {
        // Arrange
        SecretsPath = Path.Combine(CreateTemporaryDirectory().FullName, "Secrets.json");
        WriteFile("Device.json", NestedMotorJson);
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        device.Child = new NestingDevice { Password = "s3cr3t" };

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.WriteConfigurationAsync(device, CancellationToken.None));

        // Assert
        Assert.False(File.Exists(SecretsPath));
    }

    [Fact]
    public async Task WhenASecretIsRejected_ThenASaveKeepsItsReferenceAndTheStoredSecret()
    {
        // Arrange
        SecretsPath = Path.Combine(CreateTemporaryDirectory().FullName, "Secrets.json");
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "password": "first" }""");
        var storage = await ConnectWithTypesAsync(typeof(NestingDevice));
        var device = Assert.IsType<NestingDevice>(storage.Children["Device"]);
        WriteFile("Device.json", $$"""{ "$type": "{{NestingType}}", "password": "{{NestingDevice.RejectedName}}" }""");
        await storage.ReconcileAsync(Named("Device.json"));
        var reference = ReadJson("Device.json").GetProperty("password").GetString();
        device.Name = "Changed";

        // Act
        await storage.WriteConfigurationAsync(device, CancellationToken.None);

        // Assert
        var saved = ReadJson("Device.json");
        Assert.StartsWith("$secret:", reference);
        Assert.Equal("Changed", saved.GetProperty("name").GetString());
        Assert.Equal(reference, saved.GetProperty("password").GetString());
        Assert.Contains(NestingDevice.RejectedName, File.ReadAllText(SecretsPath));
    }
}
