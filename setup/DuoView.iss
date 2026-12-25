; Built by .github/workflows/setup.yml: iscc /DAppVersion=1.0.0 /DAppFiles=<published folder> setup\DuoView.iss

[Setup]
AppId={{7D0C6A52-3E0B-4B8E-9C55-2B1E6F0A9D34}
AppName=DuoView
AppVersion={#AppVersion}
AppPublisher=G-man90
AppPublisherURL=https://github.com/G-man90/DuoView
DefaultDirName={autopf}\DuoView
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19044
OutputBaseFilename=DuoView-Setup-{#AppVersion}
SetupIconFile=duoview.ico
UninstallDisplayIcon={app}\DuoView.exe
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes

[Tasks]
Name: driver; Description: "Install the virtual display driver (downloaded from Parsec, needed for the second screen)"; Check: DriverMissing
Name: firewall; Description: "Let iPads on the same network reach DuoView through Windows Firewall"
Name: desktop; Description: "Add a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#AppFiles}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "third-party.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\scripts\install-driver.ps1"; Flags: dontcopy
Source: "https://builds.parsec.app/vdd/parsec-vdd-0.45.0.0.exe"; DestDir: "{tmp}"; DestName: "parsec-vdd.exe"; ExternalSize: 517256; Hash: "e23332448fdaf5aa017cb308db5ef6855fac526a7ded05d80c039404126d5362"; Flags: external download ignoreversion; Tasks: driver

[Icons]
Name: "{autoprograms}\DuoView"; Filename: "{app}\DuoView.exe"
Name: "{autodesktop}\DuoView"; Filename: "{app}\DuoView.exe"; Tasks: desktop

[Run]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""DuoView"" program=""{app}\DuoView.exe"""; Flags: runhidden
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""DuoView"" dir=in action=allow profile=any remoteip=localsubnet program=""{app}\DuoView.exe"""; Flags: runhidden; Tasks: firewall
Filename: "{app}\DuoView.exe"; Description: "Open DuoView"; Flags: postinstall nowait skipifsilent

[UninstallRun]
Filename: "{app}\DuoView.exe"; Parameters: "--quit"; RunOnceId: "Quit"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""DuoView"" program=""{app}\DuoView.exe"""; Flags: runhidden; RunOnceId: "Firewall"

[Code]
function DriverMissing: Boolean;
begin
  Result := not RegKeyExists(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ParsecVDD')
    and not RegKeyExists(HKLM32, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ParsecVDD');
end;

{ An open DuoView would keep its files locked during an update. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  if FileExists(ExpandConstant('{app}\DuoView.exe')) then
    Exec(ExpandConstant('{app}\DuoView.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

{ The script checks Parsec's signature and adds the iPad screen sizes. }
procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if (CurStep <> ssPostInstall) or not WizardIsTaskSelected('driver') then exit;
  WizardForm.StatusLabel.Caption := 'Installing the virtual display driver...';
  ExtractTemporaryFile('install-driver.ps1');
  if not ExecAndLogOutput(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    ExpandConstant('-NoProfile -ExecutionPolicy Bypass -File "{tmp}\install-driver.ps1" -Installer "{tmp}\parsec-vdd.exe"'),
    '', SW_HIDE, ewWaitUntilTerminated, Code, nil) then Code := -1;
  Log(Format('Driver setup finished with code %d', [Code]));
  if (Code <> 0) and (Code <> 3010) then
    SuppressibleMsgBox('DuoView is installed, but the virtual display driver is not, so there is no second screen yet. '
      + 'Run this setup again to retry.', mbError, MB_OK, IDOK);
end;
