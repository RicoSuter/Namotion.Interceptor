---
title: CameraTile
navTitle: CameraTile
---

# CameraTile

A tile that shows the last picture of a camera with its title and time, and gets a new one from time to time while it is visible. A click opens the camera in full screen. It works with any subject that provides images, one that implements `IImageProvider`, such as an [RTSP camera](../../devices/RtspCamera.md). Type name: `HomeBlaze.Cameras.Components.CameraTile`.

## Arguments

| Argument | Kind of value | Default | Meaning |
|----------|---------------|---------|---------|
| `Path` | Path (Subject) | None | The [path](basics.md#paths) of the camera |
| `Label` | Text | The title of the camera, otherwise the path | The label of the tile and the title of the full screen view |
| `Interval` | Duration | `00:00:15` | The age at which the picture is replaced by a new one, at least 1 second |
| `Fit` | `Crop`, `Whole` or `Stretch` | `Crop` | How the picture fills a tile of another shape: `Crop` cuts off what does not fit, `Whole` shows the whole picture with black bars, `Stretch` distorts it |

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

## Behavior and Limits

- **Only while visible**: A tile asks for no picture while it is scrolled out of view, the browser tab is in the background or the page is closed. In full screen, the tile that was clicked pauses, and the full screen view asks every 15 seconds. Other tiles on the page go on.
- **Shared pictures**: All tiles and pages share the pictures of a camera, so several of them do not connect to it more often than the one with the shortest interval.
- **Time**: The time of day for a picture of today, otherwise also the date. A tile narrower than 160 pixels leaves out the time of a picture of today.
- **Camera fails**: The tile keeps the last picture and shows a warning, whose tooltip names the cause. The full screen view shows the cause as text. The next attempt follows after a minute, or after the interval if that is longer, so that a wrong password does not lock the login of the camera. It follows at once when the camera has been corrected.
- **Missing camera**: A tile without a `Path`, or with one that leads nowhere or to a subject that provides no images, says so in place of the picture.
- **Edited page**: A click selects the tile and does not open the full screen view.
- **Shape**: A tile fills its place in a grid cell, a canvas node or a flow row. Alone on a page it is as wide as the page, in the shape 16:9.
- **Widget block**: A [Widget](widget.md) block with the path of a camera shows the same tile with the default values, except for a camera that has its own widget. In a grid cell or a canvas node it keeps its shape instead of filling the place; use a `CameraTile` there.

## Related

- [RTSP Camera](../../devices/RtspCamera.md) - Setup of a camera
- [Overview](overview.md) - All widgets by group
