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
| `connect`, `disconnect` | Allows the iPad to connect, or removes the second screen |
| `quit` | Closes DuoView |

```json
{"version":1,"state":"streaming","soundOnViewer":true,"touch":true}
```

`state` is `off` after `disconnect`, `waiting` until an iPad connects, and
`streaming` while one is showing the screen. A command DuoView does not know gets
the same answer with an `error` field.

If the pipe is missing, DuoView is not running. Its full path is in
`%LOCALAPPDATA%\DuoView\path.txt` after its first run. Starting it twice only
shows its window.
