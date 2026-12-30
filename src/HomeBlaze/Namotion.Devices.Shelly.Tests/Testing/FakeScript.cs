namespace Namotion.Devices.Shelly.Tests.Testing;

internal sealed class FakeScript
{
    public required int Id { get; init; }

    public required string Name { get; set; }

    public required string Code { get; set; }

    public bool IsEnabled { get; set; }

    public bool IsRunning { get; set; }

    /// <summary>When set, a Script.GetCode that reaches past this offset returns a page ending in half a UTF-8 character.</summary>
    public int? UndecodableFromOffset { get; set; }
}
