using Namotion.Interceptor.Registry;

namespace HomeBlaze.Storage.Tests.RecreateOnChange;

public class StorageRecreateOnChangeTests : StorageTestBase
{
    private static readonly string LeafType = typeof(RecreatingTestLeaf).FullName!;
    private static readonly string HolderType = typeof(RecreatingTestHolder).FullName!;

    [Theory]
    [InlineData(null)]
    [InlineData("square")]
    public async Task WhenARecreateOnChangeValueOfAJsonSubjectFileChangesOrIsRemoved_ThenANewInstanceIsCreated(string? shape)
    {
        // Arrange
        WriteFile("Leaf.json", $$"""{ "$type": "{{LeafType}}", "name": "a", "shape": "round" }""");
        var storage = await ConnectAsync();
        var leaf = Assert.IsType<RecreatingTestLeaf>(storage.Children["Leaf"]);
        WriteFile("Leaf.json", shape is null
            ? $$"""{ "$type": "{{LeafType}}", "name": "a" }"""
            : $$"""{ "$type": "{{LeafType}}", "name": "a", "shape": "{{shape}}" }""");

        // Act
        await storage.ReconcileAsync();

        // Assert
        var reloaded = Assert.IsType<RecreatingTestLeaf>(storage.Children["Leaf"]);
        Assert.NotSame(leaf, reloaded);
        Assert.Equal(shape, reloaded.Shape);
    }

    [Fact]
    public async Task WhenAnOrdinaryValueOfAJsonSubjectFileChanges_ThenTheInstanceIsUpdatedInPlace()
    {
        // Arrange
        WriteFile("Leaf.json", $$"""{ "$type": "{{LeafType}}", "name": "a", "shape": "round" }""");
        var storage = await ConnectAsync();
        var leaf = Assert.IsType<RecreatingTestLeaf>(storage.Children["Leaf"]);
        WriteFile("Leaf.json", $$"""{ "$type": "{{LeafType}}", "name": "bbb", "shape": "round" }""");

        // Act
        await storage.ReconcileAsync();

        // Assert
        Assert.Same(leaf, storage.Children["Leaf"]);
        Assert.Equal("bbb", leaf.Name);
    }

    [Fact]
    public async Task WhenAConfigurationWithAChangedRecreateOnChangeValueIsWritten_ThenANewInstanceReplacesTheSubject()
    {
        // Arrange
        WriteFile("Leaf.json", $$"""{ "$type": "{{LeafType}}", "name": "a", "shape": "round" }""");
        var storage = await ConnectAsync();
        var leaf = Assert.IsType<RecreatingTestLeaf>(storage.Children["Leaf"]);
        leaf.Shape = "square";

        // Act
        await storage.WriteConfigurationAsync(leaf, CancellationToken.None);

        // Assert
        var replaced = Assert.IsType<RecreatingTestLeaf>(storage.Children["Leaf"]);
        Assert.NotSame(leaf, replaced);
        Assert.Equal("square", replaced.Shape);
        Assert.Null(leaf.TryGetRegisteredSubject());
    }

    [Fact]
    public async Task WhenANestedSubjectWithAChangedRecreateOnChangeValueIsWritten_ThenANewNestedInstanceReplacesIt()
    {
        // Arrange
        WriteFile("Holder.json", $$"""{ "$type": "{{HolderType}}", "name": "h", "child": { "$type": "{{LeafType}}", "name": "a", "shape": "round" } }""");
        var storage = await ConnectAsync();
        var holder = Assert.IsType<RecreatingTestHolder>(storage.Children["Holder"]);
        var leaf = holder.Child!;
        leaf.Shape = "square";

        // Act
        await storage.WriteConfigurationAsync(leaf, CancellationToken.None);

        // Assert
        Assert.Same(holder, storage.Children["Holder"]);
        Assert.NotSame(leaf, holder.Child);
        Assert.Equal("square", holder.Child!.Shape);
    }

    [Fact]
    public async Task WhenAConfigurationWithAChangedOrdinaryValueIsWritten_ThenTheInstanceIsKept()
    {
        // Arrange
        WriteFile("Leaf.json", $$"""{ "$type": "{{LeafType}}", "name": "a", "shape": "round" }""");
        var storage = await ConnectAsync();
        var leaf = Assert.IsType<RecreatingTestLeaf>(storage.Children["Leaf"]);
        leaf.Name = "b";

        // Act
        await storage.WriteConfigurationAsync(leaf, CancellationToken.None);

        // Assert
        Assert.Same(leaf, storage.Children["Leaf"]);
        Assert.NotNull(leaf.TryGetRegisteredSubject());
    }

    [Fact]
    public async Task WhenAHandWrittenFileHasAKeyTheSaveOmits_ThenSavingKeepsTheInstance()
    {
        // Arrange
        WriteFile("Leaf.json", $$"""{ "$type": "{{LeafType}}", "name": "a", "shape": "round", "comment": "x" }""");
        var storage = await ConnectAsync();
        var leaf = Assert.IsType<RecreatingTestLeaf>(storage.Children["Leaf"]);
        leaf.Name = "b";

        // Act
        await storage.WriteConfigurationAsync(leaf, CancellationToken.None);

        // Assert
        Assert.Same(leaf, storage.Children["Leaf"]);
        Assert.DoesNotContain("comment", File.ReadAllText(Path.Combine(StorageDirectory.FullName, "Leaf.json")));
    }
}
