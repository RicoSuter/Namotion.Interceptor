namespace Namotion.Devices.Matter.Commissioning;

/// <summary>Why commissioning with a pairing code cannot start yet.</summary>
public enum MatterCommissioningProblem
{
    /// <summary>The code names only Bluetooth, which the Matter server does not have.</summary>
    BluetoothNotAvailable,

    /// <summary>The code names only Bluetooth, and the server has neither Wi-Fi credentials nor a Thread dataset to hand to the device; setting them solves it.</summary>
    CredentialsMissing
}
