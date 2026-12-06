# Host-side helpers for testing the app in the VirtualBox VMs "win7" (Windows 7 SP1, the default) and
# "Windows 8.1". See README.md.
# Usage:  . .\Tools\VmTest\vm.ps1 ; [Use-Vm 'Windows 8.1'] ; Deploy-App ; Start-App autoplay ; Invoke-GuestUi .\my-test.ps1 ; Save-Shot name
$script:vb = 'C:\Program Files\Oracle\VirtualBox\VBoxManage.exe'
# VM name -> guest user (logged on, blank password).
$script:vmUsers = @{ 'win7' = 'Artur'; 'Windows 8.1' = 'ArturT' }
# VMware Workstation VMs (driven through vmrun): name -> @{ Vmx; User; Pass; VmPass }. Their credentials live in the
# untracked vm.local.ps1 (see vm.local.example.ps1), which adds entries here and may set $script:vmrun.
$script:vmware = @{}
$script:vmrun = $null
$local = Join-Path $PSScriptRoot 'vm.local.ps1'
if (Test-Path $local) { . $local }
foreach ($k in $script:vmware.Keys) { $script:vmUsers[$k] = $script:vmware[$k].User }
if (-not $script:vmrun) {
    $exe = Get-Process vmware -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Path
    $script:vmrun = @($(if ($exe) { Join-Path (Split-Path $exe) 'vmrun.exe' }),
        'C:\Program Files (x86)\VMware\VMware Workstation\vmrun.exe', 'C:\Program Files\VMware\VMware Workstation\vmrun.exe') |
        Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
}
if ($null -eq $script:guestPass) { $script:guestPass = '' }
$script:repo = Split-Path (Split-Path $PSScriptRoot)
$script:build = Join-Path $script:repo 'bin\Debug\net48'
$script:out = Join-Path $PSScriptRoot 'out'
New-Item -ItemType Directory -Force $script:out | Out-Null

# Selects the VM the other helpers talk to (default "win7").
function Use-Vm([string]$name) {
    if (-not $script:vmUsers.ContainsKey($name)) { throw "unknown VM '$name' (known: $($script:vmUsers.Keys -join ', '))" }
    $script:vm = $name
    $script:vmw = $script:vmware[$name]                       # $null for VirtualBox VMs
    $script:guestUser = $script:vmUsers[$name]
    if ($script:vmw) { $script:guestPass = [string]$script:vmw.Pass }
    $script:guestDir = "C:\Users\$script:guestUser\CCP"      # app build in the guest
    $script:guestUi = "C:\Users\$script:guestUser\CCPUI"     # UI Automation scripts + output in the guest
}
if ($script:vm) { Use-Vm $script:vm } else { Use-Vm 'win7' }

# ---- VMware: vmrun with the VM's encryption password (vTPM VMs are encrypted) and the guest logon ----
function Invoke-Vmrun {
    $a = @('-T', 'ws')
    if ($script:vmw.VmPass) { $a += @('-vp', $script:vmw.VmPass) }
    # Windows PowerShell drops an empty argument, so a blank password goes as "" (needs LimitBlankPasswordUse=0 in the guest).
    $a += @('-gu', $script:guestUser, '-gp', $(if ($script:guestPass) { $script:guestPass } else { '""' }), $args[0], $script:vmw.Vmx) + @($args | Select-Object -Skip 1)
    & $script:vmrun @a 2>&1 | ForEach-Object { "$_" }
}

# vmrun runs a program without capturing its output: the command goes into a .cmd file whose output is copied back.
function Invoke-VmwareGuest([string]$cmd) {
    $tmp = Join-Path $env:TEMP 'ccp-guest.cmd'
    $outFile = Join-Path $env:TEMP 'ccp-guest.txt'
    # The batch file turns %% back into %, so the inner cmd /c sees $cmd exactly as VirtualBox's cmd.exe /c would.
    $inner = $cmd.Replace('%', '%%')
    Set-Content $tmp "@echo off`r`ntype nul > C:\Windows\Temp\ccp-guest.txt`r`ncmd /d /s /c `"$inner`" > C:\Windows\Temp\ccp-guest.txt 2>&1" -Encoding ascii
    $e = @(Invoke-Vmrun copyFileFromHostToGuest $tmp 'C:\Windows\Temp\ccp-guest.cmd')
    $e += @(Invoke-Vmrun runProgramInGuest 'C:\Windows\System32\cmd.exe' '/c' 'C:\Windows\Temp\ccp-guest.cmd')
    Remove-Item $outFile -ErrorAction SilentlyContinue
    $e += @(Invoke-Vmrun copyFileFromGuestToHost 'C:\Windows\Temp\ccp-guest.txt' $outFile)
    $e | Where-Object { $_ -match '^Error' }
    if (Test-Path $outFile) { Get-Content $outFile }
}

# ---- guest commands (run in a separate, non-interactive logon session at medium integrity) ----
function Invoke-Guest([string]$cmd) {
    if ($script:vmw) { return Invoke-VmwareGuest $cmd }
    & $script:vb guestcontrol $script:vm run --username $script:guestUser "--password=$script:guestPass" `
        --exe 'C:\Windows\System32\cmd.exe' --wait-stdout --wait-stderr -- cmd.exe /c $cmd 2>&1 | ForEach-Object { "$_" }
}

function Copy-ToGuest([string]$file, [string]$dir) {
    $dest = "$dir\$([IO.Path]::GetFileName($file))"
    if ($script:vmw) { return Invoke-Vmrun copyFileFromHostToGuest "$file" $dest }
    & $script:vb guestcontrol $script:vm copyto --username $script:guestUser "--password=$script:guestPass" `
        "$file" $dest 2>&1 | ForEach-Object { "$_" }
}

# Copies a guest file into a host folder (e.g. reference captures).
function Copy-FromGuest([string]$guestFile, [string]$dir) {
    $dest = Join-Path $dir (Split-Path $guestFile -Leaf)
    if ($script:vmw) { return Invoke-Vmrun copyFileFromGuestToHost $guestFile $dest }
    & $script:vb guestcontrol $script:vm copyfrom --username $script:guestUser "--password=$script:guestPass" `
        $guestFile $dest 2>&1 | ForEach-Object { "$_" }
}

# ---- app deployment and launch (scheduled task /it = the user's visible desktop) ----
function Deploy-App {
    Stop-App | Out-Null
    Invoke-Guest "(if exist $script:guestDir\nul (rmdir /s /q $script:guestDir) else (if exist $script:guestDir del /f /q $script:guestDir))" | Out-Null
    if ($script:vmw) { return Invoke-Vmrun copyFileFromHostToGuest "$script:build" "$script:guestDir" }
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
function Send-Codes([string]$codes) {
    if ($script:vmw) { throw 'vmrun has no keyboard input: answer prompts in the VMware window (or set ConsentPromptBehaviorAdmin=0 in the guest)' }
    & $script:vb controlvm $script:vm keyboardputscancode ($codes -split ' ') | Out-Null; Start-Sleep -Milliseconds 200 }
function Send-Text([string]$text) { & $script:vb controlvm $script:vm keyboardputstring $text | Out-Null; Start-Sleep -Milliseconds 300 }
function Send-Enter { Send-Codes '1c 9c' }
function Send-AltTab { Send-Codes '38 0f 8f b8' }
function Send-AltY { Send-Codes '38 15 95 b8' }        # "Yes" on a UAC prompt
function Send-WinUp { Send-Codes 'e0 5b e0 48 e0 c8 e0 db' }
# A UAC prompt from a background process only flashes on the taskbar: Win+T, End, Enter opens it.
function Open-LastTaskbarButton { Send-Codes 'e0 5b 14 94 e0 db'; Start-Sleep -Milliseconds 500; Send-Codes 'e0 4f e0 cf'; Start-Sleep -Milliseconds 500; Send-Enter }
function Save-Shot([string]$name) {
    $f = Join-Path $script:out "$name.png"
    if ($script:vmw) { Invoke-Vmrun captureScreen $f | Out-Null; return $f }
    & $script:vb controlvm $script:vm screenshotpng $f | Out-Null; $f }
