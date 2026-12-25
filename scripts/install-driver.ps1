#Requires -RunAsAdministrator
param([Parameter(Mandatory)][string]$Installer)

$ErrorActionPreference = 'Stop'

# Started from PowerShell 7, Windows PowerShell would look for its modules in the wrong place.
$env:PSModulePath = "$PSHOME\Modules"

$signature = Get-AuthenticodeSignature -LiteralPath $Installer
$signer = if ($signature.SignerCertificate) {
    $signature.SignerCertificate.GetNameInfo('SimpleName', $false)
}
if ($signature.Status -ne 'Valid' -or $signer -ne 'Parsec Cloud, Inc.') {
    throw "Refusing to install: signature is $($signature.Status), signer is '$signer'."
}

$root = 'HKLM:\SOFTWARE\Parsec\vdd'
if (Test-Path $root) {
    $backup = Join-Path $env:ProgramData "DuoView\parsec-vdd-$(Get-Date -Format yyyyMMdd-HHmmss).reg"
    New-Item -ItemType Directory -Force (Split-Path $backup) | Out-Null
    & reg.exe export 'HKLM\SOFTWARE\Parsec\vdd' $backup | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not back up the existing Parsec settings.' }
    Write-Host "Previous values saved to $backup"
}

# Slot 4 stays free for a screen size not covered here.
$modes = @(
    @(2224, 1668),
    @(1440, 1080),
    @(1112, 834),
    @(1640, 1140)
)
for ($slot = 0; $slot -lt $modes.Count; $slot++) {
    $key = "$root\$slot"
    New-Item -Path $key -Force | Out-Null
    New-ItemProperty $key -Name width -Value $modes[$slot][0] -PropertyType DWord -Force | Out-Null
    New-ItemProperty $key -Name height -Value $modes[$slot][1] -PropertyType DWord -Force | Out-Null
    New-ItemProperty $key -Name hz -Value 60 -PropertyType DWord -Force | Out-Null
}

$setup = Start-Process -FilePath $Installer -ArgumentList '/S' -Wait -PassThru
Write-Host "Installer exit code: $($setup.ExitCode)"
exit $setup.ExitCode
