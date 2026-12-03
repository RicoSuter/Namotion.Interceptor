using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Storage.Tests;

public class StorageCreateOperationTests : StorageTestBase
{
    [Fact]
    public async Task WhenAStorageAndAFolderAreLoaded_ThenTheirCreateOperationIsOfferedOnlyInUserInterfaces()
    {
        // Arrange
        WriteFile("House/Readme.md", "# House");

        // Act
        var storage = await ConnectAsync();

        // Assert
        var house = Assert.IsType<VirtualFolder>(storage.Children["House"]);
        Assert.Equal(ExclusionTarget.Agents | ExclusionTarget.Automations, GetCreateOperation(storage).ExcludedFrom);
        Assert.Equal(ExclusionTarget.Agents | ExclusionTarget.Automations, GetCreateOperation(house).ExcludedFrom);
    }

    private static MethodMetadata GetCreateOperation(IInterceptorSubject subject)
        => subject.TryGetRegisteredSubject()!.TryGetProperty("Create")!.TryGetMethodMetadata()!;
}
