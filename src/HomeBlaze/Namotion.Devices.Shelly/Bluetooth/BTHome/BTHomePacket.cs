
namespace Namotion.Devices.Shelly.Bluetooth.BTHome;

/// <summary>
/// The objects of a BTHome v2 packet that HomeBlaze reads.
/// </summary>
/// <param name="DeviceInformation">The device information byte.</param>
/// <param name="PacketId">The packet id object (0x00), or null.</param>
/// <param name="Counter">The counter of an encrypted packet, or null for an unencrypted one.</param>
/// <param name="BatteryPercent">The battery object (0x01) in percent, or null.</param>
/// <param name="ButtonEvents">The events of the button objects (0x3A) in order, one per button; empty without one.</param>
internal readonly record struct BTHomePacket(byte DeviceInformation, byte? PacketId, uint? Counter, byte? BatteryPercent, byte[] ButtonEvents);
