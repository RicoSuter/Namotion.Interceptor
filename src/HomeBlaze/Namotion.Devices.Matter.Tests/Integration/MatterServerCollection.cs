using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Integration;

[CollectionDefinition(Name)]
public sealed class MatterServerCollection : ICollectionFixture<MatterServerFixture>
{
    public const string Name = "Matter server";
}
