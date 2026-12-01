# Controller Unlock - install (run as administrator).
# Expects ControllerUnlockCP.dll and ControllerUnlock.exe in the same folder as this script.
$ErrorActionPreference = 'Stop'
$clsid    = '{1F2375E8-1F16-4704-8941-CD550E534686}'
$here     = Split-Path -Parent $MyInvocation.MyCommand.Path
$dir      = 'C:\ProgramData\ControllerUnlock'
$taskName = 'ControllerUnlockWatcher'
$watcher  = Join-Path $here 'ControllerUnlock.exe'

foreach ($f in 'ControllerUnlockCP.dll', 'ControllerUnlock.exe') {
    if (-not (Test-Path -LiteralPath (Join-Path $here $f))) { throw "$f not found next to install.ps1." }
}

# --- Remove an older "Moonlight Unlock" install (the previous name of this project) ---------------
$oldClsid = '{7B1A3E2C-4F5D-4C8A-9E21-5A6D0B831CF4}'
Unregister-ScheduledTask -TaskName 'MoonlightUnlockWatcher' -Confirm:$false -ErrorAction SilentlyContinue
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -like '*MoonlightUnlock*lock-watcher.ps1*' } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Remove-Item "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\$oldClsid" -Force -ErrorAction SilentlyContinue
Remove-Item "HKLM:\SOFTWARE\Classes\CLSID\$oldClsid" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "$env:windir\System32\MoonlightUnlockCP.dll" -Force -ErrorAction SilentlyContinue
# Its data folder holds an encrypted copy of your password: don't leave it behind.
if (Test-Path -LiteralPath 'C:\ProgramData\MoonlightUnlock') { cmd /c rmdir /s /q '"C:\ProgramData\MoonlightUnlock"' }

# Creates the data folder securely.
# Standard users may create files and folders in ProgramData. Therefore:
#  - refuse if the folder is a junction/symlink or is owned by a non-administrator
#    (a user could have created it in advance to later read or replace files in it);
#  - set the ACL in one go: SYSTEM and Administrators full control, Users read on the folder itself
#    only (not inherited). New files such as secret.bin are then SYSTEM/Administrators-only
#    from the moment they are created;
#  - then remove anything that isn't owned by an administrator or is a reparse point.
function Initialize-DataDir([string]$dir) {
    $sidSystem = New-Object Security.Principal.SecurityIdentifier 'S-1-5-18'
    $sidAdmins = New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544'
    $sidUsers  = New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-545'
    $sidMe     = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $trusted   = @($sidSystem.Value, $sidAdmins.Value, $sidMe.Value)
    $ownerOf   = { param($p) (Get-Acl -LiteralPath $p).GetOwner([Security.Principal.SecurityIdentifier]).Value }

    if (Test-Path -LiteralPath $dir) {
        $item = Get-Item -LiteralPath $dir -Force
        if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "$dir is not a regular folder (junction/symlink?). Remove it and try again."
        }
        if ($trusted -notcontains (& $ownerOf $dir)) {
            throw "$dir was created by another user and cannot be trusted. Remove the folder and try again."
        }
    } else {
        New-Item -ItemType Directory -Path $dir | Out-Null
    }

    $inherit = [Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit'
    $none    = [Security.AccessControl.PropagationFlags]::None
    $acl = New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($sidSystem, 'FullControl', $inherit, $none, 'Allow')))
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($sidAdmins, 'FullControl', $inherit, $none, 'Allow')))
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($sidUsers, 'ReadAndExecute', 'None', $none, 'Allow')))
    Set-Acl -LiteralPath $dir -AclObject $acl
    icacls $dir /setowner '*S-1-5-32-544' | Out-Null

    foreach ($child in Get-ChildItem -LiteralPath $dir -Force) {
        $isLink = [bool]($child.Attributes -band [IO.FileAttributes]::ReparsePoint)
        if ($isLink -or $child.PSIsContainer -or ($trusted -notcontains (& $ownerOf $child.FullName))) {
            Write-Host "Removed unknown item: $($child.FullName)"
            if ($isLink) { $child.Delete() }                                       # only the link, not its target
            elseif ($child.PSIsContainer) { cmd /c rmdir /s /q "`"$($child.FullName)`"" }  # does not follow junctions
            else { Remove-Item -LiteralPath $child.FullName -Force }
        } else {
            # Inherit only the folder ACL (older versions gave Users read access to everything)
            icacls $child.FullName /reset | Out-Null
            icacls $child.FullName /setowner '*S-1-5-32-544' | Out-Null
        }
    }
}


Initialize-DataDir $dir
# A flag left over from an earlier install would make the watcher lock the PC right away.
Remove-Item -LiteralPath (Join-Path $dir 'unlocked.flag') -Force -ErrorAction SilentlyContinue

# --- Credential provider -------------------------------------------------------------------------
Copy-Item (Join-Path $here 'ControllerUnlockCP.dll') "$env:windir\System32\ControllerUnlockCP.dll" -Force

$k1 = "HKLM:\SOFTWARE\Classes\CLSID\$clsid"
New-Item -Path $k1 -Force | Out-Null
Set-ItemProperty -Path $k1 -Name '(default)' -Value 'ControllerUnlock'
New-Item -Path "$k1\InprocServer32" -Force | Out-Null
Set-ItemProperty -Path "$k1\InprocServer32" -Name '(default)' -Value "$env:windir\System32\ControllerUnlockCP.dll"
Set-ItemProperty -Path "$k1\InprocServer32" -Name 'ThreadingModel' -Value 'Both'

$k2 = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\$clsid"
New-Item -Path $k2 -Force | Out-Null
Set-ItemProperty -Path $k2 -Name '(default)' -Value 'ControllerUnlock'

# --- Auto-lock watcher ---------------------------------------------------------------------------
# A scheduled task that starts ControllerUnlock.exe when you sign in. It is only enabled when
# "Start at sign-in" is chosen in the Settings app; by default you start the watcher yourself.
Get-Process -Name 'ControllerUnlock' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
$startMode = 'click'
try {
    $settingsFile = Join-Path $dir 'settings.json'
    if (Test-Path $settingsFile) {
        $m = (Get-Content $settingsFile -Raw | ConvertFrom-Json).startMode
        if ($m) { $startMode = $m }
    }
} catch { }

$me   = "$env:USERDOMAIN\$env:USERNAME"
$act  = New-ScheduledTaskAction -Execute $watcher -Argument '--background'
$trg  = New-ScheduledTaskTrigger -AtLogOn -User $me
$prn  = New-ScheduledTaskPrincipal -UserId $me -LogonType Interactive -RunLevel Limited
$set  = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName $taskName -Action $act -Trigger $trg -Principal $prn -Settings $set -Force | Out-Null
if ($startMode -eq 'boot') {
    Enable-ScheduledTask -TaskName $taskName | Out-Null
} else {
    Disable-ScheduledTask -TaskName $taskName | Out-Null
}

Write-Host 'Installed. Open Controller Unlock Settings to set your password and button combo.'
Write-Host 'Emergency route: Safe Mode does not load the provider; or delete its registry key under Credential Providers.'
