# DuoView

Turns an iPad into a real extra monitor for a Windows laptop, over local Wi-Fi
or the laptop's own hotspot. No internet, cloud or accounts.

## Status

Phase 1 of 6: the virtual monitor connects, accepts windows, and goes away when
DuoView quits or is killed. Nothing is streamed to the iPad yet.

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

## Layout

```
src/Display/IVirtualDisplayDriver.cs  the interface a driver implements
src/Display/ParsecDriver.cs           the only driver-specific code
src/Display/DisplaySession.cs         owns the monitor and picks its mode
src/Display/DisplayMode.cs            matches a mode to any screen shape
src/Display/DisplaySettings.cs        Windows display configuration
src/App/                              tray icon and single instance
scripts/install-driver.ps1            signature check, resolutions, install
```
