# Host-side helpers for testing the app in the VirtualBox VMs "win7" (Windows 7 SP1, the default) and
# "Windows 8.1". See README.md.
# Usage:  . .\Tools\VmTest\vm.ps1 ; [Use-Vm 'Windows 8.1'] ; Deploy-App ; Start-App autoplay ; Invoke-GuestUi .\my-test.ps1 ; Save-Shot name
$script:vb = 'C:\Program Files\Oracle\VirtualBox\VBoxManage.exe'
# VM name -> guest user (logged on, blank password).
$script:vmUsers = @{ 'win7' = 'Artur'; 'Windows 8.1' = 'ArturT' }
if ($null -eq $script:guestPass) { $script:guestPass = '' }
$script:repo = Split-Path (Split-Path $PSScriptRoot)
$script:build = Join-Path $script:repo 'bin\Debug\net48'
$script:out = Join-Path $PSScriptRoot 'out'
New-Item -ItemType Directory -Force $script:out | Out-Null

# Selects the VM the other helpers talk to (default "win7").
function Use-Vm([string]$name) {
    if (-not $script:vmUsers.ContainsKey($name)) { throw "unknown VM '$name' (known: $($script:vmUsers.Keys -join ', '))" }
    $script:vm = $name
    $script:guestUser = $script:vmUsers[$name]
    $script:guestDir = "C:\Users\$script:guestUser\CCP"      # app build in the guest
    $script:guestUi = "C:\Users\$script:guestUser\CCPUI"     # UI Automation scripts + output in the guest
}
if ($script:vm) { Use-Vm $script:vm } else { Use-Vm 'win7' }

# ---- guest commands (run in a separate, non-interactive logon session at medium integrity) ----
function Invoke-Guest([string]$cmd) {
    & $script:vb guestcontrol $script:vm run --username $script:guestUser "--password=$script:guestPass" `
        --exe 'C:\Windows\System32\cmd.exe' --wait-stdout --wait-stderr -- cmd.exe /c $cmd 2>&1 | ForEach-Object { "$_" }
}

function Copy-ToGuest([string]$file, [string]$dir) {
    & $script:vb guestcontrol $script:vm copyto --username $script:guestUser "--password=$script:guestPass" `
        "$file" "$dir\$([IO.Path]::GetFileName($file))" 2>&1 | ForEach-Object { "$_" }
}

# ---- app deployment and launch (scheduled task /it = the user's visible desktop) ----
function Deploy-App {
    Stop-App | Out-Null
    Invoke-Guest "(if exist $script:guestDir\nul (rmdir /s /q $script:guestDir) else (if exist $script:guestDir del /f /q $script:guestDir))" | Out-Null
    & $script:vb guestcontrol $script:vm copyto --username $script:guestUser "--password=$script:guestPass" --recursive "$script:build" "$script:guestDir" 2>&1 | ForEach-Object { "$_" }
}

function Start-App([string]$applet) {
    $tr = "$script:guestDir\ClassicControlPanel.exe" + $(if ($applet) { " --applet $applet" } else { '' })
    Invoke-Guest "schtasks /create /tn CCPTest /tr ""$tr"" /sc once /st 23:59 /it /f >nul && schtasks /run /tn CCPTest >nul" | Out-Null
}

# A non-elevated taskkill cannot close an elevated instance; use Invoke-GuestUi with -High for that.
function Stop-App { Invoke-Guest 'taskkill /im ClassicControlPanel.exe /f' }

# ---- UI Automation on the interactive desktop ----
# Copies guest\uia.ps1 and the script, runs it through a scheduled task on the visible desktop and returns its output.
# -High runs it elevated (needed to drive an elevated app window); it needs the CCPUiHigh task, see README.md.
function Invoke-GuestUi([string]$script, [int]$timeout = 120, [switch]$High) {
    $name = [IO.Path]::GetFileName($script)
    Invoke-Guest "(if not exist $script:guestUi mkdir $script:guestUi) & del /q $script:guestUi\out.txt $script:guestUi\done.txt 2>nul" | Out-Null
    Copy-ToGuest (Join-Path $PSScriptRoot 'guest\uia.ps1') $script:guestUi | Out-Null
    Copy-ToGuest (Resolve-Path $script).Path $script:guestUi | Out-Null
    $runner = Join-Path $env:TEMP 'ccp-run.cmd'
    $lines = @(
        '@echo off',
        ('powershell -NoProfile -STA -ExecutionPolicy Bypass -Command "& {{ try {{ & ''{0}\{1}'' }} catch {{ ''ERROR: '' + $_ }} }} 2>&1 | Out-File -Encoding ascii -Width 200 {0}\out.txt"' -f $script:guestUi, $name),
        ('echo done> {0}\done.txt' -f $script:guestUi)
    )
    Set-Content $runner ($lines -join "`r`n") -Encoding ascii
    Copy-ToGuest $runner $script:guestUi | Out-Null
    if ($High) { Invoke-Guest 'schtasks /run /tn CCPUiHigh >nul' | Out-Null }
    else { Invoke-Guest "schtasks /create /tn CCPUi /tr $script:guestUi\ccp-run.cmd /sc once /st 23:59 /it /f >nul && schtasks /run /tn CCPUi >nul" | Out-Null }
    for ($i = 0; $i -lt $timeout; $i += 2) {
        Start-Sleep 2
        if ("$(Invoke-Guest "if exist $script:guestUi\done.txt echo yes")" -match 'yes') { break }
    }
    Invoke-Guest "type $script:guestUi\out.txt"
}

# ---- keyboard and screenshots (no login needed; the only way to answer UAC on the secure desktop) ----
function Send-Codes([string]$codes) { & $script:vb controlvm $script:vm keyboardputscancode ($codes -split ' ') | Out-Null; Start-Sleep -Milliseconds 200 }
function Send-Text([string]$text) { & $script:vb controlvm $script:vm keyboardputstring $text | Out-Null; Start-Sleep -Milliseconds 300 }
function Send-Enter { Send-Codes '1c 9c' }
function Send-AltTab { Send-Codes '38 0f 8f b8' }
function Send-AltY { Send-Codes '38 15 95 b8' }        # "Yes" on a UAC prompt
function Send-WinUp { Send-Codes 'e0 5b e0 48 e0 c8 e0 db' }
# A UAC prompt from a background process only flashes on the taskbar: Win+T, End, Enter opens it.
function Open-LastTaskbarButton { Send-Codes 'e0 5b 14 94 e0 db'; Start-Sleep -Milliseconds 500; Send-Codes 'e0 4f e0 cf'; Start-Sleep -Milliseconds 500; Send-Enter }
function Save-Shot([string]$name) { $f = Join-Path $script:out "$name.png"; & $script:vb controlvm $script:vm screenshotpng $f | Out-Null; $f }
