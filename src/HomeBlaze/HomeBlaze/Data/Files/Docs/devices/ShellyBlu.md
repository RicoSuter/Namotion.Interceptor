---
title: Shelly BLU Button
icon: RadioButtonChecked
---

# Shelly BLU Button

A Shelly BLU button, such as the BLU Button Tough 1 (`SBBT-002C`), is a battery powered button that broadcasts its presses over Bluetooth LE in the [BTHome v2](https://bthome.io/) format. HomeBlaze receives the broadcasts through Shelly devices that run the managed Bluetooth relay script and shows each button as a `ShellyBluButton` subject. It publishes a `ButtonEvent` for every press, so automation rules can react to single, double, triple and long presses and to holds, and it shows the battery level and the signal strength.

## How It Works

Shelly Gen2 Plus devices cannot pair BLU devices locally; they only forward them to the Shelly Cloud. With `IsBluetoothRelayEnabled` on, a [Shelly device](Shelly.md#bluetooth-relay-for-blu-devices-optional) runs the script `HomeBlaze: Bluetooth relay`, which forwards every BTHome broadcast it hears, unchanged, over the WebSocket that HomeBlaze already holds. The button subject decrypts and parses the broadcast and removes the duplicates. Every Shelly with the relay hears every button in range, so a button works anywhere in the house, and turning the relay on for more Shelly devices extends the range.

## Setup and Discovery

1. Update the Shelly that should relay (the gateway) to firmware 1.5.0 or newer, and turn on Bluetooth in its settings.
2. Add the gateway to HomeBlaze, with its password if it has one, and tick "Manage the Bluetooth relay script on this device (BLU devices)" in its edit dialog. Its `BluetoothRelayScript` shows `Running` after the next poll.
3. Press the button once, so that the gateway hears it.
4. Open the create dialog and pick Shelly BLU button. The MAC address field lists every BLU device with a button, and every encrypted BLU device, that a gateway heard in the last 10 minutes, the most recent first, with its model name when the button broadcasts one, the strongest signal, the gateway that heard it, how long ago it was heard and whether it is encrypted. A button that another subject already represents is not listed. The list is read again each time it opens, so press the button and then open the list. Pick the button: its MAC address is filled in, and its model name when the name is empty or still holds the model name of a button picked before.
5. Save. The next press shows as a `ButtonEvent` and in `LastUpdated` (`ButtonState` returns to `None` right away).

The Discover page of the create dialog lists the same heard devices, and also those that another subject already represents, marked as already added. It finishes at once and does not wait for new broadcasts, so press the button first and then open Discover (or scan again). Picking a button there fills in its MAC address and model name.

The MAC address can also be typed or pasted, as the Shelly app shows it, with colons, hyphens or no separators, in any case. When a gateway heard that button, its model name is filled in and the encryption note shows, as when it is picked.

When the button encrypts its broadcasts, also enter the encryption key from the Shelly BLE Debug app, see [Encryption](#encryption).

## Configuration

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Name` | string | "" | Display name; without it the title is "BLU button" and the MAC address |
| `MacAddress` | string | null | MAC address of the button, such as `7C:C6:B6:12:34:56` |
| `EncryptionKey` | string | null | The 32 hex characters of the encryption key when encryption is on, stored as a secret, see [Encryption](#encryption) |

```json
{
  "$type": "Namotion.Devices.Shelly.ShellyBluButton",
  "name": "Garage button",
  "macAddress": "7C:C6:B6:12:34:56"
}
```

## Encryption

A BLU button can encrypt its broadcasts (AES-CCM). To turn encryption on and get the key:

1. Turn on encryption in a Shelly app and choose a 6-digit PIN. The PIN is not the key: it only lets a phone connect to the button.
2. Install Shelly BLE Debug, the setup app of Shelly for BLU devices ([iOS](https://apps.apple.com/us/app/shelly-ble-debug/id6449539118), [Android](https://play.google.com/store/apps/details?id=cloud.shelly.bledebug)). Hold the button for about 10 seconds, then connect to it, with the PIN if asked.
3. Tap Info, copy `encryptionKey` (32 hex characters) into the encryption key field in HomeBlaze and save.
4. Press the button once. `LastUpdated` changes and `StatusMessage` stays empty. With a wrong key it shows "Decryption failed, check the encryption key".

Setting a new PIN creates a new key. If the app cannot connect or a firmware update fails, remove the button from the Bluetooth settings of the phone and try again.

The edit dialog never shows a stored key, and an empty field keeps it while the MAC address is unchanged. Saving another MAC address in the edit dialog removes the stored key unless a new one is entered, so that the dialog does not use the key of one button for another. With a key set, an unencrypted broadcast is dropped, so remove the key when you turn encryption off.

HomeBlaze keeps a window over the last 33 counters, like IPsec. A counter above the last accepted one is accepted, and so is a counter up to 32 below it that was not accepted before, which covers the copies a slower gateway delivers late. A counter that was accepted before is dropped however long ago, so a recorded broadcast cannot be replayed. The counters are not stored: after a HomeBlaze restart or a configuration change the first broadcast is accepted, so one recorded broadcast can be replayed once after each restart.

A counter more than 32 below the last accepted one is dropped. When a button was reset and counts from the start again, `StatusMessage` shows "Counter older than the last accepted one, apply the configuration again if the button was reset". Save the button in its edit dialog, which applies its configuration, and press it again.

## States and Events

`ShellyBluButton` implements `IMultiPressButtonDevice`, `IObservable<ButtonEvent>` and `IBatteryState`.

| BTHome button event | `ButtonState` | `PressCount` |
|---|---|---|
| `0x01` press, `0x02` double, `0x03` triple | `Release`, then `None` | 1, 2, 3 |
| `0x04` long, `0x05` long double, `0x06` long triple | `LongRelease`, then `None` | 1, 2, 3 |
| `0x80` hold press (`0xFE` on older BLU firmware) | `Down` (stays) | |
| `0x81` hold release | `LongRelease`, then `None` | 1 |
| `0x00` none, other values | no event | |

Every `Release` and `LongRelease` reports the count of the gesture, so a long double press is a `LongRelease` with `PressCount` 2. A hold without a hold release within 60 seconds of the last hold press ends with `LongRelease` and `PressCount` 1, so a lost release does not leave the button held; a hold release that arrives after such a timeout is ignored. A press while a hold is open first ends the hold with `LongRelease`. A hold release whose hold press was lost still reports `LongRelease`. A hold press in an encrypted broadcast that arrives after its release (its counter is below the last accepted one) is ignored. Changing the MAC address or the key ends an open hold without an event. Each change publishes a `ButtonEvent` with `DeviceId` set to the MAC address and `Timestamp` set to the time HomeBlaze received the broadcast. Which of these gestures a button sends depends on its model and firmware.

| Property | Description |
|----------|-------------|
| `ButtonState` / `PressCount` | See the table above |
| `BatteryLevel` / `IsBatteryLow` | Battery level from 0 to 1, low at 10 % or less |
| `SignalStrength` | Signal strength of the last accepted broadcast at the gateway that delivered it, in dBm |
| `LastGateway` | Title of that gateway |
| `LastUpdated` | When HomeBlaze received the last accepted broadcast |
| `StatusMessage` | Why the configuration is invalid or why broadcasts are dropped; cleared by the next accepted broadcast |

## Several Gateways

Every gateway in range forwards each broadcast, and a BLU device repeats each broadcast a few times. The button publishes each press once: an encrypted broadcast by its counter window (see [Encryption](#encryption)), an unencrypted one by its packet id, which counts as a duplicate when the same id was accepted within the last 60 seconds, also when the copies arrive out of order. While an encryption key is set, unencrypted broadcasts are rejected and `StatusMessage` says so. `SignalStrength` and `LastGateway` come from the copy that arrived first, which is not always the strongest.

## Limitations

- BLU devices with more than one button publish no events; `StatusMessage` says "Devices with more than one button are not supported yet".
- BLU sensors are not supported. The MAC address field and the Discover page list a sensor only when it encrypts its broadcasts or sends a button event, and adding one as a button shows no presses.
- The built-in BTHome components (`bthomedevice`) of Gen2 Pro, Gen3 and Gen4 devices are not read.
- A press while the WebSocket of every gateway in range is disconnected is lost, because the devices do not buffer the events.
- The counters of an encrypted button are not stored, see [Encryption](#encryption).

## Troubleshooting

- **The gateway's `BluetoothRelayScript` is `Stopped`**: Bluetooth is off in the gateway's settings, so the scan could not start; the script console says so. Turn Bluetooth on; HomeBlaze starts the script again at the next connect.
- **The gateway's `BluetoothRelayScript` is `Unsupported`**: The gateway has no Bluetooth (no ble component), or its firmware is older than 1.5.0 or unknown, see [Shelly](Shelly.md#bluetooth-relay-for-blu-devices-optional).
- **The button is never listed in the MAC address field or on the Discover page**: No gateway with a running relay is in range, or the button was not pressed in the last 10 minutes. Neither waits for new broadcasts: press the button, then open the list again, or open Discover or scan again. An encrypted button is listed with "encrypted".
- **`StatusMessage` is "Encrypted, set the encryption key"** or **"Decryption failed, check the encryption key"**: Enter the key that the Shelly BLE Debug app shows for the button, not the PIN, see [Encryption](#encryption).
- **Presses do not arrive although the button is listed**: Check `MacAddress` and `StatusMessage` of the button.

## Without a Registry

In HomeBlaze each Shelly device routes the broadcasts to every `ShellyBluButton` with the same MAC address. Code that uses the library without a registry wires a button by hand with `device.Subscribe(button.ReceiveAdvertisement)`. Wiring a button both ways delivers each broadcast twice, and the button drops the second copy as a duplicate.
