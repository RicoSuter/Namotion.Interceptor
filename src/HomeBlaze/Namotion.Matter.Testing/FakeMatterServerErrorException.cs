using System.Text.Json.Nodes;

namespace Namotion.Matter.Testing;

/// <summary>Raised by a <see cref="FakeMatterServer.Handler"/> to answer a request with an error response.</summary>
public sealed class FakeMatterServerErrorException(JsonObject response) : Exception
{
    public JsonObject Response { get; } = response;
}
