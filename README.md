# DuoView

Turns an iPad into a real extra monitor for a Windows laptop, over local Wi-Fi
or the laptop's own hotspot. No internet, cloud or accounts.

## Status

Phase 4 of 6: the virtual monitor streams to Safari on the iPad with the mouse
pointer, touch and, if you want, sound.

## Requirements

- Windows 10 21H2 or later, x64
- .NET 10 SDK
- Parsec Virtual Display Driver 0.45, installed separately: [docs/driver.md](docs/driver.md)

## Run

```powershell
dotnet run -c Release
```

DuoView lives in the notification area and connects the display on launch. It
does not need administrator rights. `DuoView.exe --quit` closes a running copy.
The first build downloads libdatachannel from GitHub and checks its SHA-256.

## Connect the iPad

1. Scan the code DuoView shows. If the network keeps devices apart, choose
   **Laptop hotspot**, then scan the code for each step. Neither way needs
   internet.
2. Safari warns that the connection is not private, because the laptop made its
   own certificate. Tap **Show Details**, then **visit this website**.
3. Tap **Start**. The floating button at the edge opens **Sound**,
   **Full screen** and **Stats**. Drag it to move it.

You can switch to other iPad apps and come back. iPadOS pauses the page while it
is hidden, and it reconnects when you return.

If Windows Firewall asks about DuoView, allow it, or the iPad cannot reach it.

## Touch

| On the iPad | On the laptop |
|---|---|
| Tap | Click |
| Tap twice | Double-click |
| Touch and move | Drag |
| Hold still for half a second | Right-click |
| Move two fingers | Scroll |

Windows does not let DuoView control apps that run as administrator.

## Sound

One click picks where sound plays: in the DuoView window, in the tray menu, or on
the iPad. It moves all of the laptop's sound, not one window's. While it plays on
the iPad the laptop is muted, and it is unmuted when you switch back, when the
iPad leaves or when DuoView quits. After a crash, the next start unmutes it.
Changing the laptop's volume does not unmute it. Use the iPad's volume buttons.

## Security

Video, sound, the pointer and touches are encrypted by WebRTC and the page by
HTTPS. The code holds a key that changes every time DuoView starts, and requests without it are refused. Pairing
each device comes in phase 5.

## Performance

Measured with headless Chrome on the same laptop (i7-7600U, HD 620), 1440 x 1080,
constant scrolling. Network time to a real iPad is not included.

| Target | Received | DuoView CPU | Drawn to displayed, median |
|---|---|---|---|
| 30 FPS | 30 FPS | 5-7% | 69 ms |
| 60 FPS | 28-40 FPS | 6-8% | 61 ms |

30 FPS is the default. The browser shared the same processor during these runs.

## Layout

```
src/Display/IVirtualDisplayDriver.cs  the interface a driver implements
src/Display/ParsecDriver.cs           the only driver-specific code
src/Display/DisplaySession.cs         owns the monitor and picks its mode
src/Display/DisplayMode.cs            matches a mode to any screen shape
src/Display/DisplaySettings.cs        Windows display configuration
src/Video/                            capture, H.264 encoding and the mouse pointer
src/Audio/                            sends sound and mutes the laptop
src/Input/                            turns touches into mouse input
src/Streaming/                        HTTPS server and WebRTC connection
src/Network/                          hotspot, addresses, codes, certificate
src/App/                              tray icon, connect window, single instance
web/                                  the page the iPad opens
scripts/install-driver.ps1            signature check, resolutions, install
```

## Third-party code

libdatachannel (MPL-2.0) with its bundled libraries, whose licences are copied to
`licenses/` in the build output. Vortice.Windows, QRCoder and NAudio (MIT).
Concentus (BSD-style).
