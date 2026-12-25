# DuoView

Turns an iPad into a real extra monitor for a Windows laptop, over local Wi-Fi
or the laptop's own hotspot. No internet, cloud or accounts.

## Status

Phase 5 of 6: the virtual monitor streams to paired iPads with the mouse pointer,
real touch and, if you want, sound. It reconnects by itself.

## Requirements

- Windows 10 21H2 or later, x64
- .NET 10 SDK
- Parsec Virtual Display Driver 0.45, installed separately: [docs/driver.md](docs/driver.md)

## Run

```powershell
dotnet run -c Release
```

DuoView lives in the notification area and does not need administrator rights.
The extra monitor appears when an iPad connects. It goes away two minutes after
the iPad leaves, or at once when you disconnect or quit. `DuoView.exe --quit`
closes a running copy. The first build downloads libdatachannel from GitHub and
checks its SHA-256.

## Connect the iPad

1. Scan the code DuoView shows. If the network keeps devices apart, choose
   **Laptop hotspot**, then scan the code for each step. Neither way needs
   internet.
2. Safari warns that the connection is not private, because the laptop made its
   own certificate. Tap **Show Details**, then **visit this website**.
3. The iPad is now paired and the screen opens. Next time, open the same page
   and it connects by itself. The floating button at the edge opens **Sound**,
   **Touch**, **Full screen**, **Add icon** and **Stats**. Drag it to move it.

You can switch to other iPad apps and come back. iPadOS pauses the page while it
is hidden, and it reconnects when you return. It also reconnects after a network
drop, after the laptop sleeps and after DuoView restarts.

The page asks the iPad to stay awake while it is open. In Low Power Mode, Safari
can wait for a touch before it plays video or stays awake. **Stats** shows
whether the screen can lock.

If Windows Firewall asks about DuoView, allow it, or the iPad cannot reach it.

### Add it to the Home Screen

In Safari, swiping down leaves full screen. Safari has no setting for this, so
DuoView goes back to full screen at your next touch. Opened from a Home Screen
icon, DuoView has no Safari around it and nothing to swipe away. **Add icon**
shows the steps, which include trusting the laptop's certificate on the iPad.
The icon keeps the address it was made with. The hotspot's address stays the
same, while a Wi-Fi address can change.

## Touch

Touches reach Windows as real touches, so apps react as they do on a laptop with
a touchscreen: swipe to scroll, pinch to zoom, hold for a right-click.

Turn the iPad's touch on or off from the DuoView window, the tray menu or the
floating button. It does not affect the laptop's own touchscreen.

Windows does not let DuoView control apps that run as administrator.

## Sound

One click picks where sound plays: in the DuoView window, in the tray menu, or on
the iPad. It moves all of the laptop's sound, not one window's. While it plays on
the iPad the laptop is muted, and it is unmuted when you switch back, when the
iPad leaves or when DuoView quits. After a crash, the next start unmutes it.
Changing the laptop's volume does not unmute it. Use the iPad's volume buttons.

## Security

Video, sound, the pointer and touches are encrypted by WebRTC and the page by
HTTPS. The code
pairs one device and then stops working. Each device gets its own key, and
requests without one are refused. The laptop keeps only a hash of each key,
encrypted for your Windows account. **Forget paired iPads** in the tray menu
removes them all.

The laptop makes its own certificate authority. It can only vouch for private
network addresses and `duoview.local`, and its key never leaves the laptop. To
stop trusting it, remove the DuoView profile in the iPad's Settings.

## Control from other programs

A local pipe lets programs you run read DuoView's state and switch touch and
sound: [docs/control.md](docs/control.md).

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
src/Input/                            gives touches to Windows
src/Streaming/                        HTTPS server and WebRTC connection
src/Network/                          hotspot, addresses, codes, pairing, certificates
src/App/                              tray icon, connect window, control pipe
src/Storage/                          encrypted files for this Windows account
web/                                  the page the iPad opens
scripts/install-driver.ps1            signature check, resolutions, install
```

## Third-party code

libdatachannel (MPL-2.0) with its bundled libraries, whose licences are copied to
`licenses/` in the build output. Vortice.Windows, QRCoder and NAudio (MIT).
Concentus (BSD-style).
