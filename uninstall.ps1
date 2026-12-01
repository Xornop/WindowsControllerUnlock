# Controller Unlock - uninstall (run as administrator)
$clsid = '{1F2375E8-1F16-4704-8941-CD550E534686}'
$here  = Split-Path -Parent $MyInvocation.MyCommand.Path

# Remove our "start on Sunshine stream" command from Sunshine's config, if it was added.
$settingsApp = Join-Path $here 'ControllerUnlockSettings.exe'
if (Test-Path -LiteralPath $settingsApp) {
    Start-Process -FilePath $settingsApp -ArgumentList '--remove-sunshine-command' -Wait -ErrorAction SilentlyContinue
}

Unregister-ScheduledTask -TaskName 'ControllerUnlockWatcher' -Confirm:$false -ErrorAction SilentlyContinue
Get-Process -Name 'ControllerUnlock' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Remove-Item "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\$clsid" -Force -ErrorAction SilentlyContinue
Remove-Item "HKLM:\SOFTWARE\Classes\CLSID\$clsid" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "$env:windir\System32\ControllerUnlockCP.dll" -Force -ErrorAction SilentlyContinue
Write-Host 'Removed (if the DLL is still loaded, it is deleted after a restart). Your data is still in C:\ProgramData\ControllerUnlock.'
