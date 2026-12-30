---
title: RTSP Camera
icon: Videocam
---

# RTSP Camera

Takes pictures with an IP camera. Most IP cameras can send their video over RTSP, a standard for video in the local network, so HomeBlaze needs no cloud. The app of the manufacturer is only needed to turn RTSP on. The camera is connected only while a picture is taken.

## Supported Cameras

A camera needs to send its video over RTSP in the format H.264. HomeBlaze connects to it over TCP, usually on port 554. H.265 is not supported, see [Video Format](#video-format).

## Setup

1. Turn on RTSP in the app or on the web page of the camera. Some cameras ask for a separate account for it, see [Addresses](#addresses).
2. In HomeBlaze, create an **RTSP camera** from the group **Cameras**.
3. Enter the stream address and the username and password of the camera.
4. Select **Test**. It takes a picture with the entered values and shows it, or says what is wrong. The picture comes only from the stream that **Image resolution** names, so the other address is not tested. It is optional and changes nothing in HomeBlaze.
5. Select **Create**.

Give the camera a fixed IP address in your router, so that its stream address stays the same.

To change a camera, open its edit dialog. An empty password field keeps the stored password, and **Test** then uses the stored one. When an address changes to another host, enter the password again, so that the stored one is not sent to another device. Without a username, the stored password is removed then.

### Addresses

The stream address depends on the brand. It starts with `rtsp://`, followed by the IP address of the camera, the port and a path. The port can be left out when it is 554. Look for "RTSP" in the manual of the camera.

| Brand | Stream address | Low resolution stream address | Login |
|---|---|---|---|
| Tapo | `rtsp://192.168.1.123:554/stream1` | `rtsp://192.168.1.123:554/stream2` | The camera account, which you create in the settings of the camera in the Tapo app. It is not the account you sign in to the app with. |

Enter the username and password in their own fields. An address with a login in front of the host, such as `rtsp://user:password@192.168.1.123/stream1`, is refused, and so is any other address that contains an `@`. Some brands want the login in another part of the address, for example after a `?`. Write an `@` in it as `%40` and a `#` as `%23`. HomeBlaze cannot recognize such a login, so the address is stored and shown in readable form, together with the password it contains. Use a separate account of the camera for it, if possible.

### Authentication

| Option | Description |
|---|---|
| Digest | The password never crosses the network in readable form. Use it whenever the camera supports it. |
| Basic | Also allows a camera that offers only basic authentication, which sends the password in readable form. When the camera offers digest, that is still used. |

With **Digest**, a camera that offers only basic authentication gives an error, so that a device that pretends to be the camera cannot get the readable password.

### Low Resolution for Small Devices

HomeBlaze decodes one frame of the video for each picture. On a small device, such as a Raspberry Pi, this takes long for a camera with a high resolution. Enter the low resolution stream address of the camera and set **Image resolution** to **Low**, and pictures are taken from that stream. Without a low resolution address, they are still taken from the stream in full resolution.

### Video Format

HomeBlaze supports only H.264. Newer cameras often send H.265, also called HEVC, and then give an error that names the format. There are two ways to solve it:

- Change the video format to H.264 in the app or on the web page of the camera.
- Use the address of a stream that sends H.264. This is often the low resolution one; enter it as the stream address.

## Configuration

| Property | Type | Default | Description |
|---|---|---|---|
| `Name` | string | `Camera` | **Name**: Title |
| `StreamUrl` | string | | **Stream address**: Address of the stream in full resolution. Empty stops the camera. |
| `LowResolutionStreamUrl` | string | | **Low resolution stream address**: Address of the stream in low resolution, if the camera has one |
| `Username` | string | | **Username**: User of the camera. Empty for a camera without a login. |
| `Password` | string | | **Password**: Password of that user, stored as a secret |
| `Authentication` | enum | `Digest` | **Authentication**: `Digest` or `Basic`, see [Authentication](#authentication) |
| `ImageResolution` | enum | `Full` | **Image resolution**: `Full` or `Low`, the stream that pictures are taken from |

```json
{
  "$type": "Namotion.Devices.RtspCameras.RtspCamera",
  "name": "Driveway",
  "streamUrl": "rtsp://192.168.1.123:554/stream1",
  "lowResolutionStreamUrl": "rtsp://192.168.1.123:554/stream2",
  "username": "homeblaze",
  "password": null,
  "authentication": "Digest",
  "imageResolution": "Full"
}
```

## State

| Property | Description |
|---|---|
| `LatestImage` | The last picture that was taken. Empty after a restart and after a change of the address that pictures are taken from. |
| `Status` | `Stopped` without a stream address, `Running` when the camera is configured and the last picture, if there was one, did not fail, `Unavailable` when it failed, `Error` when the stream address is not valid |
| `StatusMessage` | The cause of the status |

`Running` does not mean that the camera can be reached now: HomeBlaze only finds out when it takes the next picture.

## Operations

| Operation | Description |
|---|---|
| `View` | Shows the camera in full screen, with a new picture every 15 seconds. Only for people: agents and automations cannot use it. |
| `CaptureImage` | **Capture image**: Takes a new picture and shows it. It waits up to 15 seconds for the camera. Decoding the picture comes on top. HomeBlaze decodes one picture at a time, and a small device needs longer for it. |

## Widgets

A `CameraTile` on a [page](../administration/pages.md) shows the last picture of a camera with its title and time. A tile narrower than 160 pixels leaves out the time of a picture of today. A click opens the camera in full screen. Type name: `HomeBlaze.Cameras.Components.CameraTile`.

| Argument | Kind of value | Default | Meaning |
|---|---|---|---|
| `Path` | Path (Subject) | None | The [path](../administration/widgets/basics.md#paths) of the camera |
| `Label` | Text | The title of the camera, otherwise the path | The label of the tile |
| `Interval` | Duration | `00:00:15` | The age at which the picture is replaced by a new one, at least 1 second |
| `Fit` | `Crop`, `Whole` or `Stretch` | `Crop` | How the picture fills a tile of another shape: `Crop` cuts off what does not fit, `Whole` shows the whole picture with black bars, `Stretch` distorts it |

For a camera stored as `Devices/Driveway.json`:

~~~~markdown
:: HomeBlaze.Cameras.Components.CameraTile Path=/Devices/Driveway Interval=00:01:00
::
~~~~

A [Widget](../administration/widgets/widget.md) block with the path of the camera shows the same tile with the default values.

A tile only asks for a picture while it is visible: not while it is scrolled out of view, the browser tab is in the background or the page is closed. All tiles and pages share the pictures of a camera, so several of them do not connect to it more often than the one with the shortest interval.

When the camera provides no picture, the tile keeps the last one and shows a warning, whose tooltip names the cause. The full screen view shows the cause as text. The next attempt follows after a minute, or after the interval if that is longer, so that a wrong password does not lock the login of the camera. It follows at once when the camera has been corrected.

## Interfaces

`ICamera`, `IConfigurable`, `IMonitoredService`, `ITitleProvider`, `IIconProvider`

## Troubleshooting

Messages name only the IP address and port of the camera, never the rest of the address or the login.

| Message | Cause and fix |
|---|---|
| "... did not answer." | The IP address or port is wrong, the camera is off, or RTSP is not turned on. |
| "... refused the login." | The username or password is wrong or missing. Many cameras use a separate account for RTSP, not the login of the app. |
| "... offers only basic authentication. ..." | To allow it, set **Authentication** of the camera in HomeBlaze to **Basic**. The password is then sent in readable form, see [Authentication](#authentication). |
| "... answered with error 404." | The path of the address, the part after the port, is wrong. |
| "... sends H.265. Only H.264 is supported: ..." | See [Video Format](#video-format). |
| "... sent no complete picture within 15 seconds." | The connection is slow, or the camera sends full pictures too rarely. Set the interval of key frames (also called I-frames) of the camera to a few seconds, or use the low resolution stream. |
