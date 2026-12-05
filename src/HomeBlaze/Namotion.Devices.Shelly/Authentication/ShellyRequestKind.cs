namespace Namotion.Devices.Shelly.Authentication;

internal enum ShellyRequestKind
{
    /// <summary>Only reads.</summary>
    Poll,

    /// <summary>Changes the device, for example starts a movement.</summary>
    Command,

    /// <summary>Stops a movement, so it is held back as little as possible.</summary>
    Stop
}
