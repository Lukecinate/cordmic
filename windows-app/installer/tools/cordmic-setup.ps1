<#
  CordMic machine-wide setup, called (elevated) by the NSIS installer/uninstaller.
    -Action Install   : firewall rule for UDP 50005 + scheduled task that de-prioritises the tether adapter
    -Action Uninstall : removes both
#>
param(
    [Parameter(Mandatory)][ValidateSet('Install', 'Uninstall')][string]$Action,
    [string]$InstallDir = $PSScriptRoot,
    [int]$Port = 50005
)
$ErrorActionPreference = 'Continue'
$ruleName = 'CordMic (UDP 50005)'
$taskPath = '\CordMic\'
$taskName = 'SetTetherMetric'
$logDir   = Join-Path $env:ProgramData 'CordMic'
# Audit follow-up: the SYSTEM task runs a copy of set-tether-metric.ps1 from here, never from the install folder
# (which the user may have chosen, e.g. C:\CordMic, where standard users could otherwise edit it).
$binDir   = Join-Path $logDir 'bin'

# 0.6.1 (audit L6), extended: never reuse a junction/symlink; Administrators own the folder and everything in it, only
# Administrators and SYSTEM can write, Users can read and run. The whole DACL is replaced (not merged), so entries
# left by whoever created the folder before the installer ran are dropped, and children inherit only these entries.
function Protect-CordMicDir([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        [IO.Directory]::Delete($Path)   # removes the link itself, never the target's contents
    }
    New-Item -ItemType Directory -Force -Path $Path | Out-Null
    $admins = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')
    $system = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')
    $users  = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-545')
    $inherit = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
    $none = [System.Security.AccessControl.PropagationFlags]::None
    $acl = New-Object System.Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($admins, 'FullControl', $inherit, $none, 'Allow')))
    $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($system, 'FullControl', $inherit, $none, 'Allow')))
    $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($users, 'ReadAndExecute', $inherit, $none, 'Allow')))
    $acl.SetOwner($admins)
    Set-Acl -LiteralPath $Path -AclObject $acl
    & "$env:SystemRoot\System32\icacls.exe" $Path /setowner '*S-1-5-32-544' /T /C /Q | Out-Null
    & "$env:SystemRoot\System32\icacls.exe" (Join-Path $Path '*') /reset /T /C /Q | Out-Null
}
Protect-CordMicDir $logDir
Start-Transcript -Path (Join-Path $logDir 'setup.log') -Append | Out-Null

# Pre-0.3.0 product name: its rule/task are removed too, so upgrades leave nothing behind.
$legacyRule     = 'UsbMic (UDP 50005)'
$legacyTaskPath = '\UsbMic\'

function Remove-All {
    foreach ($r in @($ruleName, $legacyRule)) {
        Get-NetFirewallRule -DisplayName $r -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    }
    foreach ($p in @($taskPath, $legacyTaskPath)) {
        Unregister-ScheduledTask -TaskPath $p -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    }
}

# 0.7.2: undo the mic-only settings on tethering adapters Windows still knows (DNS back to DHCP, default routes allowed).
function Reset-TetherAdapters {
    $pattern = 'Remote NDIS|RNDIS|UsbNcm|USB NCM|\bNCM\b|SAMSUNG Mobile USB|Android USB Ethernet'
    foreach ($a in @(Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object { $_.InterfaceDescription -match $pattern -or $_.Name -match $pattern })) {
        foreach ($fam in 'IPv4', 'IPv6') { Set-NetIPInterface -InterfaceIndex $a.ifIndex -AddressFamily $fam -IgnoreDefaultRoutes Disabled -ErrorAction SilentlyContinue }
        Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ResetServerAddresses -ErrorAction SilentlyContinue
    }
}

if ($Action -eq 'Uninstall') {
    Reset-TetherAdapters
    Remove-All
    Remove-Item -LiteralPath $binDir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Output 'CordMic: firewall rule and task removed'
    Stop-Transcript | Out-Null
    exit 0
}

Remove-All
$exe = Join-Path (Split-Path $InstallDir -Parent) 'CordMic.exe'
if (-not (Test-Path $exe)) { $exe = Join-Path $InstallDir 'CordMic.exe' }

# 0.6.1 (audit H1): inbound UDP from the phone only. The rule starts scoped to 127.0.0.1 (nothing from the network);
# the SYSTEM task below sets the tether network to Private and scopes the rule to the tether subnet whenever the
# phone connects. Upgrades remove the old LocalSubnet/Any rule above and create this one.
New-NetFirewallRule -DisplayName $ruleName -Description 'CordMic: audio from the phone over USB tethering (tether subnet only)' `
    -Direction Inbound -Action Allow -Protocol UDP -LocalPort $Port -Program $exe `
    -RemoteAddress 127.0.0.1 -Profile Private | Out-Null
Write-Output "firewall rule added for $exe"

# The install folder itself is locked down too (the NSIS installer already did this before extracting files; this
# repeats it with a full DACL replacement). Only a folder named CordMic is touched.
$appDir = Split-Path $InstallDir -Parent
if ((Split-Path $appDir -Leaf) -eq 'CordMic') { Protect-CordMicDir $appDir; Write-Output "install folder permissions restricted" }

# Fresh admin-only copy of the task script; a stale or pre-planted bin folder is replaced, not reused.
$bin = Get-Item -LiteralPath $binDir -Force -ErrorAction SilentlyContinue
if ($bin -and ($bin.Attributes -band [IO.FileAttributes]::ReparsePoint)) { [IO.Directory]::Delete($binDir) }
elseif ($bin) { Remove-Item -LiteralPath $binDir -Recurse -Force -ErrorAction SilentlyContinue }
New-Item -ItemType Directory -Force -Path $binDir | Out-Null
Copy-Item -LiteralPath (Join-Path $InstallDir 'set-tether-metric.ps1') -Destination $binDir -Force
& "$env:SystemRoot\System32\icacls.exe" $binDir /reset /T /C /Q | Out-Null
$script = Join-Path $binDir 'set-tether-metric.ps1'
if (-not (Test-Path -LiteralPath $script)) { Write-Output "could not copy the task script to $binDir"; Stop-Transcript | Out-Null; exit 1 }
$taskArgs = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$script`""
$sub = '&lt;QueryList&gt;&lt;Query Id="0" Path="Microsoft-Windows-NetworkProfile/Operational"&gt;&lt;Select Path="Microsoft-Windows-NetworkProfile/Operational"&gt;*[System[(EventID=10000 or EventID=10001)]]&lt;/Select&gt;&lt;/Query&gt;&lt;/QueryList&gt;'
$xml = @"
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>CordMic: beri prioritas rendah ke adapter USB tethering HP agar internet tetap lewat LAN/Wi-Fi.</Description>
  </RegistrationInfo>
  <Triggers>
    <EventTrigger><Enabled>true</Enabled><Subscription>$sub</Subscription></EventTrigger>
    <BootTrigger><Enabled>true</Enabled></BootTrigger>
    <LogonTrigger><Enabled>true</Enabled></LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT2M</ExecutionTimeLimit>
    <Priority>7</Priority>
    <StartWhenAvailable>true</StartWhenAvailable>
    <Enabled>true</Enabled>
  </Settings>
  <Actions Context="Author">
    <Exec><Command>powershell.exe</Command><Arguments>$([System.Security.SecurityElement]::Escape($taskArgs))</Arguments></Exec>
  </Actions>
</Task>
"@
Register-ScheduledTask -TaskPath $taskPath -TaskName $taskName -Xml $xml -Force | Out-Null
Write-Output "scheduled task $taskPath$taskName registered"
# Apply once now in case the phone is already plugged in.
Start-ScheduledTask -TaskPath $taskPath -TaskName $taskName -ErrorAction SilentlyContinue
Stop-Transcript | Out-Null
exit 0
