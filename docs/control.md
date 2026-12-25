# Controlling DuoView from another app

DuoView listens on the named pipe `\\.\pipe\DuoView.Command`. Only the same
Windows user can open it. Send one command per line, in UTF-8 ending with `\n`.
DuoView answers each with one line of JSON.

| Command | Effect |
|---|---|
| `status` | Reports the state |
| `watch` | Keeps sending the state each time it changes, until you close the pipe |
| `open` | Shows the DuoView window |
| `sound laptop`, `sound viewer` | Chooses where sound plays |
| `touch on`, `touch off` | Lets touches on the iPad reach the laptop, or not |
| `resolution large`, `resolution balanced`, `resolution sharp` | Changes the size of the picture |
| `quality low`, `quality standard`, `quality high` | Sends up to 4, 8 or 16 Mbps |
| `fps 30`, `fps 60` | Changes the frame rate |
| `usage` | Reports the state with a `usage` field |
| `connect`, `disconnect` | Allows the iPad to connect, or removes the second screen |
| `quit` | Closes DuoView |

```json
{"version":1,"state":"streaming","soundOnViewer":true,"touch":true,"resolution":"balanced","quality":"standard","fps":60}
```

Picture choices apply while streaming and are remembered. A new resolution takes
about a second, during which the iPad picture pauses.

`usage` adds this. The numbers cover the last second, so ask at most once a second:

```json
"usage":{"cpuPercent":5.4,"memoryMb":176,"stream":{"width":1440,"height":1080,"fps":58.7,"mbps":7.8,"maxMbps":8},"network":{"roundTripMs":9,"lossPercent":0}}
```

`cpuPercent` is a share of the whole laptop. `stream` and `network` are `null`
while no iPad is showing the screen. `fps` drops to 0 when nothing on the screen
moves. `maxMbps` falls below the chosen quality when the network is weak.
`watch` never sends usage, only changes to the rest.

`state` is `off` after `disconnect`, `waiting` until an iPad connects, and
`streaming` while one is showing the screen. A command DuoView does not know gets
the same answer with an `error` field.

If the pipe is missing, DuoView is not running. Its full path is in
`%LOCALAPPDATA%\DuoView\path.txt` after its first run. Starting it twice only
shows its window.
