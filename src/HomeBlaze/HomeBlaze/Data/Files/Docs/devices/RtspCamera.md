---
title: RTSP Camera
icon: Videocam
---

# RTSP Camera

Shows live video of an IP camera and takes pictures with it. A camera that supports ONVIF can also be [moved](#pan-tilt-and-zoom), show its [position](#position) and report [motion](#motion). Most IP cameras can send their video over RTSP, a standard for video in the local network, so HomeBlaze needs no cloud. The app of the manufacturer is only needed to turn RTSP on. The video is opened only while a picture is taken or somebody watches it. HomeBlaze also asks a camera with an **ONVIF port** for its position when HomeBlaze starts or the configuration of the camera changes. While **Report motion** is on, it asks the camera all the time whether it sees motion.

## Supported Cameras

A camera needs to send its video over RTSP in the format H.264. HomeBlaze connects to it over TCP, usually on port 554. H.265 is not supported, see [Video Format](#video-format).

## Setup

1. Turn on RTSP in the app or on the web page of the camera. Some cameras ask for a separate account for it, see [Addresses](#addresses).
2. In HomeBlaze, open the create dialog. Pick the camera on the **Discover** page, or an **RTSP camera** from the group **Cameras** when it is not listed there, see [Discovery](#discovery).
3. Enter the username and password of the camera.
4. For a camera from the Discover page, select **Read addresses**, which fills in the stream addresses. Otherwise enter them by hand, see [Addresses](#addresses).
5. Select **Test**. It takes a picture with the entered values and shows it, or says what is wrong. The picture comes only from the stream that **Image resolution** names, so the other address is not tested. It is optional and changes nothing in HomeBlaze.
6. Select **Create**.

Give the camera a fixed IP address in your router, so that its stream address stays the same.

To change a camera, open its edit dialog. An empty password field keeps the stored password, and **Read addresses** and **Test** then use the stored one. When an address changes to another host, enter the password again, so that the stored one is not sent to another device. Without a username, the stored password is removed then.

### Discovery

The Discover page of the create dialog finds cameras that support ONVIF, a standard of many brands for cameras in the local network. It asks with a multicast query on UDP port 3702, and lists each camera with the name, the model and the address it answers with. Some cameras need ONVIF to be turned on in their app or on their web page. A camera that is already added is recognized when its `StreamUrl` contains the same IP address. There is one entry for each address, so a recorder with several cameras is listed once.

The query reaches only the network the HomeBlaze host is in. A camera in another network, or HomeBlaze in a container on a bridge network, does not see it. Enter the values by hand then.

**Read addresses** asks the camera over ONVIF for its streams. It takes the H.264 stream with the largest picture as the stream address and the smallest other one of the same lens as the low resolution stream address. It saves nothing, and when it fails, the entered values stay as they are. The password is only sent as a digest, never in readable form, and only the entered or discovered address is contacted, whatever addresses the camera names. Some cameras put the login into the stream address they return, which is then stored and shown in readable form.

It also works for a camera that was not discovered: enter `rtsp://` and the IP address of the camera as the stream address, and its **ONVIF port**. The port is 2020 for Tapo and often 80 or 8000 for other brands.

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

## Using the Camera

### Who May See and Move a Camera

The [roles](../administration/authorization.md) of a person decide:

- **See**: Pictures and live video need the right to read `LatestImage`, which `reader` has. It is also enough for a tile or the full screen view to make the camera take a new picture. Who sees the pictures also sees why one could not be taken, which can name the address of the camera. **Capture image** shows a picture to everybody who may run it, also when only `LatestImage` is denied. To hide a camera completely, deny `read` on its path, such as `Devices/Driveway/**`. Live video that is already playing ends within a few seconds when a change of the roles hides the camera, or when the person is locked or removed or their password changes.
- **Move**: The buttons need the right to run `Move`, which `operator` has.
- **Visitors who are not signed in**, such as a tablet on the wall, see the cameras that the roles of `anonymous` allow. They cannot move a camera, whatever these roles are, because `Move` asks for confirmation.

### Live Video

A camera opens in full screen with live video from `StreamUrl`. A [CameraTile](../administration/widgets/camera-tile.md#live-video) with `Mode=Live` plays the video from `LowResolutionStreamUrl`, or from `StreamUrl` without one. HomeBlaze passes the video on without decoding it, so this works on a small device as well. There is no sound.

After the last viewer left, the connection to the camera stays open for another 10 seconds, so that coming back needs no new connection. **Keep live video open (seconds)** in the edit dialog changes this time.

A browser can start a video only with a key frame (also called I-frame). This is a complete picture; between two of them, the camera sends only what changes. Whoever opens a camera that somebody already watches, or comes back while the connection is still open, therefore waits for the next key frame. When a camera sends one only every 10 seconds, this takes up to 10 seconds. To shorten it, set a shorter interval of key frames in the camera. A later version of HomeBlaze could keep the video since the last key frame and send it first, so that every video starts at once.

### Pan, Tilt and Zoom

HomeBlaze can move a camera that supports it over ONVIF. It needs `OnvifPort` and the username and password of the camera, and only the host of `StreamUrl` is contacted. The camera says what it can do: some only pan and tilt, others only zoom. HomeBlaze asks it once, and again after a failure, after its configuration was changed or HomeBlaze was restarted. After a refused login, HomeBlaze waits one minute before it sends the login again, because some cameras lock an account after several wrong ones. Correcting the login ends this wait.

The full screen view of such a camera has a **Move the camera** button to the left of the close button. It shows and hides the buttons that move the camera, in the corner at the bottom right: four that pan and tilt and two that zoom, only for what the camera can do. They are hidden each time the view opens. Without an **ONVIF port** in the settings of the camera, HomeBlaze cannot know whether the camera moves, so the button is always there and shows a hint about the port instead.

- **Hold and release**: The camera moves while a button is held and stops when it is released. It also stops when the finger or the mouse leaves the button, a second finger touches the screen, the buttons are hidden, or the page is left.
- **Keyboard**: Move the focus to a button with the Tab key and hold the Space or Enter key.
- **A move fails**: The cause shows above the buttons until they are hidden or one is pressed again, and the camera is asked again only when a button is pressed again.
- **No "Move the camera" button**: Your roles do not allow [moving the camera](#who-may-see-and-move-a-camera), the camera says that it cannot be moved, or it did not say what it can do, for example because it is off. In the last case, the log names the cause. Open the view again to repeat it.

The camera moves for 2 seconds at a time, which a held button repeats every second, so it also stops when HomeBlaze, the browser or the network fails. Moving does not change the `Status` of the camera.

A recorder or a camera with several lenses offers several videos. HomeBlaze moves the one that `StreamUrl` shows, and refuses to move anything when the camera does not name that address over ONVIF.

### Position

`Pan`, `Tilt` and `Zoom` show where the camera looks, and `MoveToPosition` sends it there, for example back to where it looked before somebody moved it. The camera has to support it over ONVIF, and it needs the same settings as moving it with the buttons.

| Value | Range |
|---|---|
| `Pan` | From -100 % at the left end to 100 % at the right end |
| `Tilt` | From -100 % at the lower end to 100 % at the upper end |
| `Zoom` | From 0 % all the way out to 100 % all the way in |

Agents and automations read these values as -1 to 1 for pan and tilt, and 0 to 1 for zoom. `MoveToPosition` keeps what is left empty, but the camera moves pan and tilt only together, so enter both or none. `Move`, `StopMovement` and `MoveToPosition` replace each other.

HomeBlaze does not ask for the position all the time. It reads it:

- once when HomeBlaze starts or the configuration of the camera changes,
- once when the full screen view of the camera opens,
- after `Move`, `StopMovement` and `MoveToPosition`, about every second until the position stays the same, for at most 30 seconds. While a button is held, the position does not change in HomeBlaze.

A movement by the app of the camera or by another program is therefore seen only at the next reading.

A value is empty while it is not known: the camera does not report it, as many do for the zoom, or the last reading failed. The log then names the cause once. Neither `Status` nor moving the camera depends on it.

### Motion

HomeBlaze can show whether the camera sees motion, for example to turn on a light. This is off by default. To turn it on:

1. Turn on motion detection in the app or on the web page of the camera. The camera decides what counts as motion, such as its sensitivity and its areas.
2. In HomeBlaze, open the edit dialog of the camera and check that it has an **ONVIF port**, a username and a password.
3. Turn on **Report motion**.

HomeBlaze then asks the camera all the time, day and night, also while nobody watches. It sends a request over ONVIF that the camera answers as soon as something changes, or after 30 seconds, and asks again. No video is transferred for it, and live video, pictures and movement work in the meantime. Only the host of `StreamUrl` is contacted, but the camera can name another port for these requests, so a firewall between HomeBlaze and the camera has to allow it.

The state is called **Motion**, or `IsPresent` in automations:

| Value | Meaning |
|---|---|
| Yes | At least one rule or lens of the camera reports motion. |
| No | The camera answers and reports no motion. |
| Empty | Not known: **Report motion** is off, the camera does not answer, or HomeBlaze has just started to ask it. |

These ONVIF topics are read, and all others, such as people, tampering or line crossing, are ignored:

| Topic | Value |
|---|---|
| `RuleEngine/CellMotionDetector/Motion` | `IsMotion` |
| `VideoSource/MotionAlarm` | `State` |

A camera that reports motion only under another topic always shows no motion. Some cameras report only changes, so motion that began before HomeBlaze asked is not shown. When a camera does not support renewing a subscription, **Motion** becomes empty for a moment about twice a minute.

When the camera cannot be asked, `MotionStatusMessage` says why, and `Status` does not change. HomeBlaze tries it again after 1, 2, 4, 8 and then every 15 seconds, but after a refused login only after a minute, because some cameras lock an account after several wrong logins.

## Configuration

| Property | Type | Default | Description |
|---|---|---|---|
| `Name` | string | `Camera` | **Name**: Title |
| `StreamUrl` | string | | **Stream address**: Address of the stream in full resolution. Empty stops the camera. |
| `LowResolutionStreamUrl` | string | | **Low resolution stream address**: Address of the stream in low resolution, if the camera has one. Live tiles play it. |
| `Username` | string | | **Username**: User of the camera. Empty for a camera without a login. |
| `Password` | string | | **Password**: Password of that user, stored as a secret |
| `Authentication` | enum | `Digest` | **Authentication**: `Digest` or `Basic`, see [Authentication](#authentication) |
| `ImageResolution` | enum | `Full` | **Image resolution**: `Full` or `Low`, the stream that pictures are taken from |
| `StreamIdleTimeout` | TimeSpan | `00:00:10` | **Keep live video open (seconds)**: How long the connection for live video stays open after the last viewer left, so that coming back needs no new connection |
| `OnvifPort` | integer | | **ONVIF port**: Port of ONVIF on the host of `StreamUrl`, filled in by [Discovery](#discovery). Empty when it is not known. [Pan, tilt and zoom](#pan-tilt-and-zoom), the [position](#position) and [motion](#motion) need it, video and pictures do not. |
| `DetectMotion` | boolean | `false` | **Report motion**: Whether the camera is asked all the time for [motion](#motion). Needs `OnvifPort`. |

```json
{
  "$type": "Namotion.Devices.RtspCameras.RtspCamera",
  "name": "Driveway",
  "streamUrl": "rtsp://192.168.1.123:554/stream1",
  "lowResolutionStreamUrl": "rtsp://192.168.1.123:554/stream2",
  "username": "homeblaze",
  "password": null,
  "authentication": "Digest",
  "imageResolution": "Full",
  "streamIdleTimeout": "00:00:10",
  "onvifPort": 2020,
  "detectMotion": false
}
```

## State

| Property | Description |
|---|---|
| `LatestImage` | The last picture that was taken. Empty after a restart and after a change of the address that pictures are taken from. |
| `Pan`, `Tilt`, `Zoom` | Where the camera looks when its [position](#position) was read the last time. Empty while it is not known. |
| `IsStreaming` | Whether a connection for live video is open. It stays open for the `StreamIdleTimeout` after the last viewer left. |
| `IsPresent` | Whether the camera reports [motion](#motion), shown as **Motion**. Empty while it is not known. |
| `MotionStatusMessage` | Why the camera cannot report motion. Empty while it can, or while `DetectMotion` is off. |
| `Status` | `Stopped` without a stream address, `Running` when the camera is configured and the last attempt to get a picture or video, if there was one, did not fail, `Unavailable` while the last attempt with one of the addresses failed or while live video keeps breaking off within 15 seconds (until taking a picture succeeds), `Error` when one of the addresses is not valid |
| `StatusMessage` | The cause of the status |

`Running` does not mean that the camera can be reached now: HomeBlaze only finds out when it connects the next time.

The icon of the camera is red when the status is `Unavailable` or `Error`, gray when the camera is stopped or HomeBlaze has neither a picture nor live video of it, and green otherwise.

## Operations

| Operation | Description |
|---|---|
| `View` | **View**: Shows the camera in full screen to a person who [may see it](#who-may-see-and-move-a-camera), with live video, or with a new picture every 15 seconds in a browser that cannot play it, and with [buttons to move it](#pan-tilt-and-zoom) if the camera supports that. Only for people: agents and automations cannot use it. |
| `CaptureImage` | **Capture image**: Takes a new picture and shows it. It waits up to 15 seconds for the camera. Decoding the picture comes on top. HomeBlaze decodes one picture at a time, and a small device needs longer for it. |
| `Move` | **Move**: Pans, tilts and zooms at the given speeds for 2 seconds, or until it is called again or stopped. The dialog takes each speed as -100 to 100 %. Positive is right, up and in. Disabled without `OnvifPort`. Only for people: agents and automations cannot use it. |
| `StopMovement` | **Stop**: Stops the movement. Disabled without `OnvifPort`. |
| `MoveToPosition` | **Move to position**: Moves the camera to a [position](#position) and returns before it gets there. Disabled without `OnvifPort`. Only for people: agents and automations cannot use it. |

## Widgets

A [CameraTile](../administration/widgets/camera-tile.md) on a page shows the last picture or the live video of the camera and opens it in full screen.

## Interfaces

`ICamera`, `ICameraMovementController`, `ICameraPositionState`, `ICameraPositionController`, `IPresenceSensor`, `IVideoStreamProvider`, `IConfigurable`, `IMonitoredService`, `ITitleProvider`, `IIconProvider`

## Troubleshooting

Messages name only the IP address and port of the camera, never the rest of the address or the login.

| Message | Cause and fix |
|---|---|
| "... did not answer." | The IP address or port is wrong, the camera is off, or RTSP is not turned on. For **Read addresses**, `Move` and motion, ONVIF is not turned on or its port is wrong, or another port of the camera, which the camera names itself, does not answer. |
| "... stopped sending video." | The camera restarted, was turned off or lost its connection to the network. HomeBlaze connects again as long as somebody watches. |
| "... took longer than 30 seconds to answer." | The camera answers **Read addresses** very slowly. Try it again or enter the addresses by hand. |
| "... refused the login." | The username or password is wrong or missing. Many cameras use a separate account for RTSP, not the login of the app. After several wrong logins, some cameras also refuse the right one for some minutes, so wait or restart the camera. For `Move` and `StopMovement`, the user may also lack the right to move the camera, and for motion the right to read events. |
| "... offers only basic authentication. ..." | To allow it, set **Authentication** of the camera in HomeBlaze to **Basic**. The password is then sent in readable form, see [Authentication](#authentication). |
| "... answered with error 404." | The path of the address, the part after the port, is wrong. For **Read addresses**, `Move` and motion, the port is not the one of ONVIF. |
| "... answered with error ...", with another number, after **Read addresses** or `Move` | The camera cannot answer the question or does not accept the movement. Numbers from 300 to 399 mean that it redirects, often to https, which is not supported: allow http for ONVIF on the camera. An offline channel of a recorder also ends **Read addresses**. When reading keeps failing, enter the addresses by hand. |
| "... answered with error ...", as `MotionStatusMessage` | The camera refuses to report motion. Numbers from 300 to 399 mean that it redirects, often to https, which is not supported: allow http for ONVIF on the camera. Some cameras allow only a few subscriptions at a time, which other programs, such as a recorder, also use. |
| "... sent data that cannot be read." | For **Read addresses**, `Move` and motion, the port is not the one of ONVIF, for example the one of RTSP. |
| "... offers its video only in H.265. ...", "... names no stream in H.264." | **Read addresses** found no stream that HomeBlaze can use. See [Video Format](#video-format). |
| "... sent an address that cannot be used." | The camera named an address over https, which is not supported: allow http for ONVIF on the camera. This also concerns `Move` and motion. For **Read addresses**, it can also be one that is not an RTSP address: enter the addresses by hand then. |
| "The camera offers no pan, tilt or zoom over ONVIF.", "The camera cannot pan.", "The camera cannot tilt.", "The camera cannot zoom." | The camera does not support this movement, or does not offer it over ONVIF. |
| "The camera cannot move to a position over ONVIF.", "The camera cannot zoom to a position over ONVIF." | The camera can only be moved with `Move` and the buttons. For the second message, leave the zoom empty. |
| "The position of the camera is not known. ...", in the log | The rest of the message is the cause, which is the same as for `Move`. |
| "... offers no events over ONVIF, so it cannot report motion." | The camera cannot report motion this way. Turn off **Report motion**. |
| "The camera has no valid ONVIF port." | Enter the **ONVIF port** of the camera, see [Discovery](#discovery). |
| "... has several video sources and does not name the configured stream address, ..." | HomeBlaze does not know which lens or camera to move, see [Pan, Tilt and Zoom](#pan-tilt-and-zoom). Use **Read addresses** to get an address that it names, which is the one of the largest picture. For another lens or camera, enter its address exactly as the camera names it over ONVIF, including everything after the `?`. |
| "... sends H.265. Only H.264 is supported: ..." | See [Video Format](#video-format). |
| "... sent no complete picture within 15 seconds." | The connection is slow, or the camera sends full pictures too rarely. Set the interval of key frames (also called I-frames) of the camera to a few seconds, or use the low resolution stream. |
