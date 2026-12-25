# Virtual display driver

DuoView uses the Parsec Virtual Display Driver 0.45. It is proprietary, so it is
not included in this repository.

The setup does the steps below for you. They are for running DuoView from its
source code.

## Install

1. Download <https://builds.parsec.app/vdd/parsec-vdd-0.45.0.0.exe>.
2. In PowerShell as administrator, from the repository folder:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\install-driver.ps1 -Installer <path to the exe>
   ```

The script stops unless the signature is valid and the signer is
`Parsec Cloud, Inc.`. It exports any existing custom resolutions to
`%ProgramData%\DuoView` before changing them.

Verified file: 517,256 bytes, SHA-256
`E23332448FDAF5AA017CB308DB5EF6855FAC526A7DED05D80C039404126D5362`.

## Registry values

Under `HKLM\SOFTWARE\Parsec\vdd\<slot>`, as DWORDs `width`, `height` and `hz`:

| Slot | Mode | For |
| --- | --- | --- |
| 0 | 2224 x 1668 @ 60 | iPad Air 3, native |
| 1 | 1440 x 1080 @ 60 | 4:3 iPads, reduced |
| 2 | 1112 x 834 @ 60 | 4:3 iPads, low |
| 3 | 1640 x 1140 @ 60 | 10.9 and 11 inch iPads, reduced |
| 4 | free | a screen not covered above |

The driver has its own 16:9, 16:10, 3:2 and 4:3 modes. DuoView picks the
closest shape available. The driver reads these values when its adapter starts.

## Uninstall

1. Quit DuoView.
2. Windows Settings > Apps > Installed apps > Parsec Virtual Display Driver > Uninstall.
3. If the Parsec key did not exist before DuoView, remove it in PowerShell as
   administrator:

   ```powershell
   Remove-Item 'HKLM:\SOFTWARE\Parsec\vdd' -Recurse
   ```

   If it did exist, restore the export instead with `reg import <file>.reg`.
