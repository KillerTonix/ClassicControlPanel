# VmTest: run the app inside the Windows 7 reference VM

Tests the real backends (registry, Explorer COM, netapi32, UAC) on Windows 7 SP1 and Windows 8.1, using the VirtualBox VMs `win7` (user `Artur`, the default) and `Windows 8.1` (user `ArturT`; select it with `Use-Vm 'Windows 8.1'`). The host is Windows 10, so these code paths can't be checked there.

## One-time guest setup (already done on `win7` and `Windows 8.1`)

1. **Blank-password guest logons.** `VBoxManage guestcontrol` logs on as `Artur` with a blank password. Windows refuses that by default, so this is set from an elevated prompt inside the VM:
   `HKLM\SYSTEM\CurrentControlSet\Control\Lsa\LimitBlankPasswordUse = 0`
   The VM uses NAT, so nothing outside the host can reach it. Set the value back to 1 to undo.
2. **Elevated UI task.** Guest commands run at medium integrity and can't drive an elevated window (UIPI). For that, `Invoke-GuestUi -High` uses the scheduled task `CCPUiHigh`. Register it once from an elevated prompt in the VM:
   `schtasks /create /tn CCPUiHigh /tr C:\Users\<user>\CCPUI\ccp-run.cmd /sc once /st 23:59 /it /rl highest /f`
3. **.NET Framework 4.8** (Windows 8.1 ships with 4.5.1): run Microsoft's offline installer `ndp48-x86-x64-allos-enu.exe /q /norestart` elevated, then restart the VM.

The `Windows 8.1` VM elevates administrators without a prompt (`ConsentPromptBehaviorAdmin = 0`), so UAC tests there need no Alt+Y.

## VMware Workstation VMs (`win11`)

`Use-Vm win11` drives a VMware VM through `vmrun` (VMware Tools must be running in the guest). Its `.vmx` path, guest user and passwords go in the untracked `vm.local.ps1`; copy `vm.local.example.ps1`. Windows 11 needs a virtual TPM, so VMware encrypts the VM and `vmrun` needs that encryption password (`VmPass`). The one-time setup is the same as above: `LimitBlankPasswordUse = 0` for a blank guest password (otherwise `vmrun` reports "The guest OS does not support empty passwords"), and the `CCPUiHigh` task. `vmrun` can't type, so `Send-Codes` and the UAC helpers don't work there. Answer UAC in the VMware window, or set `ConsentPromptBehaviorAdmin = 0` in the guest. `Save-Shot` uses `vmrun captureScreen`.

## Use

```powershell
dotnet build ClassicControlPanel.csproj -c Debug
. .\Tools\VmTest\vm.ps1
Deploy-App                      # copies bin\Debug\net48 to C:\Users\Artur\CCP
Start-App autoplay              # opens an applet on the visible desktop
Invoke-GuestUi .\my-test.ps1    # runs a UI Automation script there and prints its output
Save-Shot autoplay-1            # Tools\VmTest\out\autoplay-1.png
Invoke-Guest 'reg query HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers\UserChosenExecuteHandlers'
```

A guest test script dot-sources the helpers that `Invoke-GuestUi` copies next to it. They run under PowerShell 2.0: there is no `-in`; use `-contains`.

```powershell
. (Join-Path (Split-Path $MyInvocation.MyCommand.Path) uia.ps1)   # both VMs; PowerShell 2.0 has no $PSScriptRoot in scripts
$w = Get-AppWindow
$combo = @(Find-All $w ([System.Windows.Automation.ControlType]::ComboBox))[0]
Select-Combo $combo 'Take no action'
Click-Name $w 'Apply'
Get-Status $w                   # "status: Your changes have been applied."
```

## Tips

- **UAC prompts** run on the secure desktop. Answer them from the host with `Send-AltY`. If the request came from a background process, the prompt only flashes on the taskbar; open it first with `Open-LastTaskbarButton`.
- **Owned dialogs** (PromptDialog, message boxes) are children of the main window in the UI Automation tree. `Wait-Window` looks there.
- **Elevated instances** can only be closed or driven from an elevated script (`-High`).
- **Command-line quoting:** cmd arguments containing quotes don't survive `guestcontrol run`. Put such commands in a `.cmd` file, then use `Copy-ToGuest` and `Invoke-Guest`.
- **Your own password:** while a test changes `Artur`'s password, set `$script:guestPass` to the new one, or every guest command fails to log on.
