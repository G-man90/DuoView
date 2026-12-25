# DuoView

Turns an iPad into a real extra monitor for a Windows laptop, over local Wi-Fi
or the laptop's own hotspot. No internet, cloud or accounts.

## Status

All six planned phases are built: a virtual monitor that streams to paired iPads
with the mouse pointer, real touch and, if you want, sound. It reconnects by itself
and adapts to the network.

## Install

1. Download **DuoView-Setup** from the
   [latest release](https://github.com/G-man90/DuoView/releases/latest) and open it.
2. Windows may say it does not recognize the app, because it is not signed.
   Choose **More info**, then **Run anyway**.
3. Keep both boxes ticked. One downloads the Parsec Virtual Display Driver from
   Parsec and checks its signature. The other lets devices on the same network
   reach DuoView through Windows Firewall.

It needs 64-bit Windows 10 21H2 or later, and internet for the driver only.

To remove it, uninstall DuoView in Windows Settings. The driver stays, since other
apps can use it: [docs/driver.md](docs/driver.md) shows how to remove it too. Your
settings stay in `%LOCALAPPDATA%\DuoView`.

## Run from source

With the .NET 10 SDK and the [driver](docs/driver.md) installed:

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
icon, DuoView has no Safari around it, and your first touch asks for full screen
to hide the iPad's status bar. **Full screen** in the menu turns that off, and
DuoView remembers it. **Add icon** shows the steps, which include trusting the laptop's certificate on the iPad.
The icon keeps the address it was made with. The hotspot's address stays the
same, while a Wi-Fi address can change.

## Touch

Touches reach Windows as real touches, so apps react as they do on a laptop with
a touchscreen: swipe to scroll, pinch to zoom, hold for a right-click.

Turn the iPad's touch on or off from the DuoView window, the tray menu or the
floating button. It does not affect the laptop's own touchscreen.

Windows does not let DuoView control apps that run as administrator.

iPadOS keeps the bottom edge for its own swipes, where the Windows taskbar also
is. Short taps there reach the taskbar, while a swipe up from it belongs to the
iPad. An app that fills the screen covers the taskbar, as it does on any monitor.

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

## Picture settings

Open **Settings** in the DuoView window, which also shows what DuoView is using, or
right-click the tray icon. Choices apply at once and are remembered.

| Setting | Choices |
|---|---|
| Resolution | Large text, **Balanced** or Sharp. On an iPad Air 3: 1112 x 834, 1440 x 1080 or 2224 x 1668 |
| Picture quality | Low (4 Mbps), **Standard** (8 Mbps) or High (16 Mbps) |
| Frame rate | 30 or **60 FPS** |

Quality is a ceiling. When the network loses data or falls behind, DuoView sends
less, then fewer frames below 4 Mbps, and climbs back once it is clear. **Stats**
on the iPad shows the current limit.

DuoView keeps one line of numbers a second in `%LOCALAPPDATA%\DuoView\performance.csv`
while an iPad is connected: the choices above, FPS, delay, data lost, processor
and memory use, how many touches began along the bottom edge and how low, and the size
of the page. It stays on the laptop, never holds what is on the screen, and stops growing at about 4 MB.

## Performance

Measured on the laptop (i7-7600U, HD 620) with Quick Sync, 1440 x 1080, 8 Mbps.
Headless Chrome on the same processor stood in for the iPad, so its Wi-Fi and
screen are not included.

| Frame rate | Small moving area | DuoView CPU | Memory |
|---|---|---|---|
| 30 FPS | 30 FPS received | 5% | 175 MB |
| 60 FPS | 59 FPS received | 6% | 175 MB |

With the whole screen scrolling, this laptop drew and received about 28 FPS at
either setting, 64 ms (60 FPS) to 74 ms (30 FPS) from drawing to display. Encoding
one frame takes 12 to 18 ms. The delay on a real iPad has not been measured.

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
