using System.Reflection;
using System.Reflection.Emit;

namespace HomeBlaze.History.Tests;

public class HistoryJsonTests
{
    [Fact]
    public void WhenTypesAreFromNonCollectibleAssemblies_ThenTheyShareOptions()
    {
        // Act
        var shapeOptions = HistoryJson.GetOptions(typeof(HistorizableShape));
        var readingOptions = HistoryJson.GetOptions(typeof(FieldValue?));

        // Assert
        Assert.Same(shapeOptions, readingOptions);
    }

    [Fact]
    public void WhenTypesAreFromCollectibleAssembly_ThenTheyGetOptionsOfTheirAssembly()
    {
        // Arrange
        var module = AssemblyBuilder
            .DefineDynamicAssembly(new AssemblyName("CollectiblePlugin"), AssemblyBuilderAccess.RunAndCollect)
            .DefineDynamicModule("CollectiblePlugin");
        var firstType = module.DefineType("FirstValue", TypeAttributes.Public).CreateType();
        var secondType = module.DefineType("SecondValue", TypeAttributes.Public).CreateType();

        // Act
        var firstOptions = HistoryJson.GetOptions(firstType);
        var secondOptions = HistoryJson.GetOptions(secondType);
        var json = HistoryJson.Serialize(Activator.CreateInstance(firstType)!, firstType);

        // Assert
        Assert.Same(firstOptions, secondOptions);
        Assert.NotSame(HistoryJson.GetOptions(typeof(HistorizableShape)), firstOptions);
        Assert.Equal("{}", json.GetRawText());
    }
}
