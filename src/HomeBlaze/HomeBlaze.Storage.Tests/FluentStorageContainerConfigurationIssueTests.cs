using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Storage.Tests;

public class FluentStorageContainerConfigurationIssueTests : StorageTestBase
{
    private static readonly string MotorType = typeof(Samples.Motor).FullName!;

    [Fact]
    public async Task WhenAValueOfASubjectFileCannotBeRead_ThenASaveKeepsItAsItWasRead()
    {
        // Arrange: with escapes that no .NET string can hold, so the text itself has to be written.
        WriteFile("Motor.json", $$"""{ "$type": "{{MotorType}}", "name": "Belt", "targetSpeed": "fast \uD800" }""");
        var storage = await ConnectAsync();
        var motor = Assert.IsType<Samples.Motor>(storage.Children["Motor"]);
        motor.Name = "Changed";

        // Act
        var isWritten = await storage.WriteConfigurationAsync(motor, CancellationToken.None);

        // Assert
        Assert.True(isWritten);
        var saved = await File.ReadAllTextAsync(GetFullPath("Motor.json"));
        Assert.Contains("\"name\": \"Changed\"", saved);
        Assert.Contains("\"targetSpeed\": \"fast \\uD800\"", saved);
    }

    [Fact]
    public async Task WhenThePropertyOfAnUnreadableValueIsChanged_ThenTheNewValueReplacesItForGood()
    {
        // Arrange
        WriteFile("Motor.json", $$"""{ "$type": "{{MotorType}}", "targetSpeed": "fast" }""");
        var storage = await ConnectAsync();
        var motor = Assert.IsType<Samples.Motor>(storage.Children["Motor"]);
        var defaultSpeed = motor.TargetSpeed;

        // Act
        motor.TargetSpeed = defaultSpeed + 1;
        await storage.WriteConfigurationAsync(motor, CancellationToken.None);
        var saved = await File.ReadAllTextAsync(GetFullPath("Motor.json"));
        motor.TargetSpeed = defaultSpeed;
        await storage.WriteConfigurationAsync(motor, CancellationToken.None);

        // Assert
        Assert.DoesNotContain("fast", saved);
        Assert.DoesNotContain("fast", await File.ReadAllTextAsync(GetFullPath("Motor.json")));
    }

    [Fact]
    public async Task WhenASetterRejectsTheDefaultOfAKeyThatTheFileNoLongerHas_ThenASaveDoesNotWriteTheKey()
    {
        // Arrange
        WriteFile("Device.json", $$"""{ "$type": "{{typeof(RequiredNameDevice).FullName}}", "name": "Belt", "channel": 1 }""");
        var storage = await ConnectAsync();
        var device = Assert.IsType<RequiredNameDevice>(storage.Children["Device"]);
        WriteFile("Device.json", $$"""{ "$type": "{{typeof(RequiredNameDevice).FullName}}", "channel": 2 }""");
        await storage.ReconcileAsync(Named("Device.json"));

        // Act
        await storage.WriteConfigurationAsync(device, CancellationToken.None);

        // Assert
        Assert.Equal(2, device.Channel);
        Assert.Contains("\"name\": \"Belt\"", await File.ReadAllTextAsync(GetFullPath("Device.json")));
    }

    [Fact]
    public async Task WhenASetterRejectsAValueOfANewFile_ThenItsSubjectIsCreatedWithoutTheValue()
    {
        // Arrange
        var type = typeof(NestingDevice).FullName;
        WriteFile("Device.json", $$"""
            { "$type": "{{type}}", "child": { "$type": "{{type}}", "name": "{{NestingDevice.RejectedName}}" }, "otherChild": { "$type": "{{type}}" } }
            """);

        // Act
        var storage = await ConnectAsync();

        // Assert -- the rejected child does not stay in the context
        var device = Assert.IsType<NestingDevice>(Assert.Single(storage.Children).Value);
        Assert.Null(device.Child);
        Assert.NotNull(device.OtherChild);
        Assert.Equal(2, Context!.GetService<ISubjectRegistry>().KnownSubjects.Keys.Count(subject => subject is NestingDevice));
    }

    [Fact]
    public async Task WhenAFileHasAKeyThatNamesNoSetting_ThenItIsIgnoredAndTheSubjectIsSaved()
    {
        // Arrange
        WriteFile("Motor.json", $$"""{ "$type": "{{MotorType}}", "name": "Belt", "enabeld": false }""");
        var storage = await ConnectAsync();
        var motor = Assert.IsType<Samples.Motor>(storage.Children["Motor"]);

        // Act
        var isWritten = await storage.WriteConfigurationAsync(motor, CancellationToken.None);

        // Assert
        Assert.True(isWritten);
    }
}
