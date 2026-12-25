namespace Namotion.Devices.Matter.Tests;

internal static class MatterControllerTestExtensions
{
    /// <summary>Gets the Thread entry that commissioning names on the current connection, or null for none.</summary>
    public static string? GetThreadEntryId(this MatterController controller)
        => controller.Session.Connection is { } connection ? controller.ThreadBorderRouter.Monitor.GetDatasetId(connection) : null;
}
