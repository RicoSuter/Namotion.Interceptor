---
title: CameraTile
navTitle: CameraTile
---

# CameraTile

A tile that shows a camera with its title: its last picture, which is replaced by a new one from time to time, or its live video. A click opens the camera in full screen, with live video if the camera has any and a button that shows the controls to [pan, tilt and zoom](../../devices/RtspCamera.md#pan-tilt-and-zoom) if it can do that. It works with any subject that provides images, one that implements `IImageProvider`, such as an [RTSP camera](../../devices/RtspCamera.md). Live video needs one that also implements `IVideoStreamProvider`, which an RTSP camera does. Type name: `HomeBlaze.Cameras.Components.CameraTile`.

## Arguments

| Argument | Kind of value | Default | Meaning |
|----------|---------------|---------|---------|
| `Path` | Path (Subject) | None | The [path](basics.md#paths) of the camera |
| `Label` | Text | The title of the camera, otherwise the path | The label of the tile and the title of the full screen view |
| `Mode` | `Snapshot` or `Live` | `Snapshot` | `Snapshot` shows pictures, `Live` shows live video, see [Live Video](#live-video) |
| `Interval` | Duration | `00:00:15` | The age at which the picture is replaced by a new one, at least 1 second. `Live` uses it only in a browser that cannot play the video. |
| `Fit` | `Crop`, `Whole` or `Stretch` | `Crop` | How the picture or the video fills a tile of another shape: `Crop` cuts off what does not fit, `Whole` shows the whole picture with black bars, `Stretch` distorts it |

## Samples

HomeBlaze ships no sample camera, so the tile of this sample has no `Path` and says so. For a camera stored as `Devices/Driveway.json`, add `Path=/Devices/Driveway`:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.Components.GridLayout Rows=1 Columns=3 CellAspectRatio=1:1
::: Cell Row=0 Column=0
:::: HomeBlaze.Cameras.Components.CameraTile Interval=00:01:00
::
~~~~

:: HomeBlaze.Components.GridLayout Rows=1 Columns=3 CellAspectRatio=1:1
::: Cell Row=0 Column=0
:::: HomeBlaze.Cameras.Components.CameraTile Interval=00:01:00
::

## Live Video

A tile with `Mode=Live` plays the video of the camera in low resolution, so that several of them fit on a page. The full screen view plays the full resolution, whatever the mode of the tile.

- **State**: "Live" shows in place of the time while the video plays. "Connecting" and "Retrying" show together with the time of the last picture, which stays until the video plays.
- **Only while visible**: The video stops while the tile is not visible or its own full screen view is open. The connection to the camera closes some time after the last viewer left, by default [10 seconds](../../devices/RtspCamera.md#live-video). All viewers of the same resolution share one connection.
- **Interrupted**: The tile connects to HomeBlaze again every 2 seconds and shows a warning, whose tooltip names the cause. The full screen view shows the cause as text.
- **Browser cannot play it**: The tile shows pictures as with `Snapshot` and says "No live video". The full screen view shows a picture every 15 seconds. An iPhone needs iOS 17.1 or later, and one that saves power can refuse to play.
- **Camera without live video**: The tile says so in place of the picture.

Choose `Snapshot` for a page that is always open and does not need live video, because each live tile keeps receiving video as long as it is visible.

## Behavior and Limits

- **Only while visible**: A tile asks for no picture while it is scrolled out of view, the browser tab is in the background or the page is closed. In full screen, the tile that was clicked pauses. Other tiles on the page go on.
- **Shared pictures**: All tiles and pages share the pictures of a camera, so several of them do not connect to it more often than the one with the shortest interval.
- **Time**: The time of day for a picture of today, otherwise also the date. A tile narrower than 160 pixels leaves out the time of a picture of today.
- **Camera fails**: The tile keeps the last picture and shows a warning, whose tooltip names the cause. The full screen view shows the cause as text. The next picture is tried after a minute, or after the interval if that is longer. Live video is tried again within about 20 seconds, but after a refused login only after a minute, so that a wrong password does not lock the login of the camera. Both are tried at once when the camera has been corrected.
- **Missing camera**: A tile without a `Path`, or with one that leads nowhere or to a subject that provides no images, says so in place of the picture.
- **Roles**: A tile with a camera that the roles hide looks like one with a path that leads nowhere. Who may not read the `LatestImage` of the camera sees "Your roles do not allow seeing this camera." in place of pictures and live video, see [who may see and move a camera](../../devices/RtspCamera.md#who-may-see-and-move-a-camera).
- **Edited page**: A click selects the tile and does not open the full screen view.
- **Shape**: A tile fills its place in a grid cell, a canvas node or a flow row. Alone on a page it is as wide as the page, in the shape 16:9.
- **Widget block**: A [Widget](widget.md) block with the path of a camera shows the same tile with the default values, except for a camera that has its own widget. In a grid cell or a canvas node it keeps its shape instead of filling the place; use a `CameraTile` there.

## Related

- [RTSP Camera](../../devices/RtspCamera.md) - Setup of a camera
- [Overview](overview.md) - All widgets by group
