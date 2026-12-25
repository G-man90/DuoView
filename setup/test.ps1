# Installs the setup on a clean machine, runs DuoView, then uninstalls it. Meant for the build machine only.
param([Parameter(Mandatory)][string]$Setup)

$ErrorActionPreference = 'Stop'
$app = "$env:ProgramFiles\DuoView"
$log = Join-Path $env:RUNNER_TEMP 'setup.log'

function Check([string]$what, [bool]$passed) {
    if ($passed) { Write-Host "ok   $what"; return }
    $details = if (Test-Path $log) { (Get-Content $log | Select-String 'driver|parsec|signature|exit code|error|fail|exception' | Select-Object -Last 25) -join '%0A' }
    Write-Host "::error::Failed: $what%0A$details"
    exit 1
}

function Ask([string]$command) {
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', 'DuoView.Command', 'InOut')
    try {
        $pipe.Connect(1000)
        $writer = [IO.StreamWriter]::new($pipe); $writer.AutoFlush = $true
        $writer.WriteLine($command)
        [IO.StreamReader]::new($pipe).ReadLine()
    } catch { '' } finally { $pipe.Dispose() }
}

function Wait([scriptblock]$condition, [int]$seconds = 30) {
    for ($i = 0; $i -lt $seconds * 2; $i++) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 500 }
    $false
}

function Rules { @(Get-NetFirewallRule -DisplayName DuoView -ErrorAction SilentlyContinue).Count }

foreach ($round in 'install', 'update') {
    $run = Start-Process $Setup "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=`"$log`"" -PassThru
    Check "$round finishes" ($run.WaitForExit(240000) -and $run.ExitCode -eq 0)
    Check "$round leaves one firewall rule" ((Rules) -eq 1)
    if ($round -eq 'install') {
        foreach ($file in 'DuoView.exe', 'datachannel.dll', 'msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll', 'licenses\third-party.txt') {
            Check "has $file" (Test-Path "$app\$file")
        }
        Check 'driver is installed' ((Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ParsecVDD') -or
            (Test-Path 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\ParsecVDD'))
        Check 'iPad sizes are added' ((Get-ItemProperty 'HKLM:\SOFTWARE\Parsec\vdd\0').width -eq 2224)
        Check 'driver answers' (@(Get-PnpDevice -PresentOnly | Where-Object { $_.FriendlyName -like 'Parsec Virtual Display*' -and $_.Status -eq 'OK' }).Count -gt 0)
    }

    Start-Process "$app\DuoView.exe"
    Check "$round`: DuoView answers" (Wait { (Ask 'status') -match '"state"' })
    Write-Host (Ask 'usage')
}

$run = Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru
Check 'uninstall finishes' $run.WaitForExit(120000)
Check 'DuoView is closed and removed' (Wait { -not (Test-Path "$app\DuoView.exe") -and -not (Get-Process DuoView -ErrorAction SilentlyContinue) })
Check 'firewall rule is removed' ((Rules) -eq 0)
Write-Host '::notice::Setup installs, updates, runs and uninstalls'
