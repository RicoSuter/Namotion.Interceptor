namespace HomeBlaze.Energy.Blazor.Editing.Devices;

/// <summary>A value or a wallbox of the installation that an address can lead to.</summary>
/// <param name="Path">The address.</param>
/// <param name="Name">The name of the device and of the value, as the owner knows them.</param>
/// <param name="Rank">How well it fits, from 0 for the best. Those from <see cref="OnlyWhenSearchedRank"/> on are of use only to who looks for them.</param>
internal sealed record DeviceValue(string Path, string Name, int Rank)
{
    public const int OnlyWhenSearchedRank = 10;
}
