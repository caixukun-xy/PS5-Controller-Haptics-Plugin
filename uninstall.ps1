# DS5Haptics 一键卸载脚本
# 移除托盘程序、开机自启、vdsd 服务与 vDS 桥接文件，并清理 HidHide 对 DualSense 的隐藏项。
# USB/IP 与 HidHide 驱动会保留（可能被其他软件使用），卸载完成后会提示手动卸载方式。

[CmdletBinding()]
param(
    [switch]$NoPause,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$script:LogPath = Join-Path $env:TEMP 'DS5Haptics-uninstall.log'

function Test-IsAdmin {
    try {
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
        $principal = New-Object Security.Principal.WindowsPrincipal($identity)
        return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    } catch {
        return $false
    }
}

function Write-Log {
    param(
        [Parameter(Mandatory = $true)][string]$Message,
        [string]$Level = 'INFO'
    )
    $line = '[' + (Get-Date -Format 'HH:mm:ss') + '][' + $Level + '] ' + $Message
    if ($Level -eq 'ERROR') { Write-Host $Message -ForegroundColor Red }
    elseif ($Level -eq 'WARN') { Write-Host $Message -ForegroundColor Yellow }
    else { Write-Host $Message }
    try { Add-Content -LiteralPath $script:LogPath -Value $line -Encoding UTF8 } catch { }
}

if (-not (Test-IsAdmin) -and -not $DryRun) {
    Write-Host ''
    Write-Host '  DS5Haptics 一键卸载' -ForegroundColor Cyan
    Write-Host '  卸载需要管理员权限，正在弹出授权窗口，请点「是」...'
    $argLine = '-NoProfile -ExecutionPolicy Bypass -File "' + $PSCommandPath + '"'
    if ($NoPause) { $argLine = $argLine + ' -NoPause' }
    try {
        Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argLine | Out-Null
    } catch {
        Write-Host ('  未获得管理员权限：' + $_.Exception.Message) -ForegroundColor Red
        if (-not $NoPause) { Read-Host '按回车键退出' | Out-Null }
        exit 1
    }
    exit 0
}

try {
    Set-Content -LiteralPath $script:LogPath -Value ('=== DS5Haptics 卸载 ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ===') -Encoding UTF8
} catch { }

$pfRoot = [Environment]::GetEnvironmentVariable('ProgramW6432')
if ([string]::IsNullOrWhiteSpace($pfRoot)) { $pfRoot = $env:ProgramFiles }

$vdsDir = Join-Path $pfRoot 'vDS'
$vdsDataDir = Join-Path $env:ProgramData 'vDS'
$trayDir = Join-Path $env:LOCALAPPDATA 'DS5Haptics'
$hidHideCli = Join-Path $pfRoot 'Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe'
$uninstallKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\DS5Haptics'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

Write-Host ''
Write-Host '  ============================================' -ForegroundColor Cyan
Write-Host '   DS5Haptics v8.2 一键卸载' -ForegroundColor Cyan
Write-Host '  ============================================' -ForegroundColor Cyan
if ($DryRun) { Write-Host '  [DryRun] 仅预览，不会修改系统。' -ForegroundColor Yellow }

$exitCode = 0
try {
    # 1. 托盘程序 + 自启
    if ($DryRun) {
        Write-Log '[DryRun] 结束 DS5Haptics.exe 进程'
        Write-Log '[DryRun] 删除开机自启项 HKCU Run\DS5BluetoothHaptics'
    } else {
        Write-Log '结束 DS5Haptics 托盘进程...'
        $procs = @(Get-Process -Name 'DS5Haptics' -ErrorAction SilentlyContinue)
        foreach ($p in $procs) {
            try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { }
        }
        if ($procs.Count -gt 0) { Start-Sleep -Milliseconds 300 }
        try {
            Remove-ItemProperty -Path $runKey -Name 'DS5BluetoothHaptics' -ErrorAction SilentlyContinue
            Write-Log '已移除开机自启项'
        } catch {
            Write-Log ('移除开机自启项失败：' + $_.Exception.Message) 'WARN'
        }
    }

    # 2. 停止并删除 vdsd 服务
    $svc = Get-Service -Name 'vdsd' -ErrorAction SilentlyContinue
    if ($svc) {
        if ($DryRun) {
            Write-Log '[DryRun] 停止并删除系统服务 vdsd'
        } else {
            try {
                if ($svc.Status -ne 'Stopped') {
                    Stop-Service -Name 'vdsd' -Force -ErrorAction Stop
                    (Get-Service -Name 'vdsd').WaitForStatus('Stopped', [TimeSpan]::FromSeconds(12))
                    Write-Log '已停止 vdsd 服务'
                }
            } catch {
                Write-Log ('停止 vdsd 服务失败：' + $_.Exception.Message) 'WARN'
            }
            $out = & sc.exe delete vdsd 2>&1 | Out-String
            if ($LASTEXITCODE -eq 0) { Write-Log '已删除 vdsd 服务' }
            else { Write-Log ('删除 vdsd 服务失败：' + $out.Trim()) 'WARN' }
        }
    } else {
        Write-Log 'vdsd 服务不存在，跳过'
    }

    # 3. 清理 HidHide 隐藏的 DualSense 设备与失效白名单
    if (Test-Path -LiteralPath $hidHideCli -PathType Leaf) {
        if ($DryRun) {
            Write-Log '[DryRun] 取消 HidHide 中 DualSense 设备的隐藏项，并清理失效白名单'
        } else {
            try {
                $devOut = (& $hidHideCli --dev-list 2>$null | Out-String)
                foreach ($line in ($devOut -split "`r?`n")) {
                    if ($line -match 'VID&0002054C' -and $line -match '"([^"]+)"') {
                        $inst = $Matches[1]
                        & $hidHideCli --dev-unhide $inst 2>$null | Out-Null
                        Write-Log ('已取消 HidHide 隐藏：' + $inst)
                    }
                }
            } catch {
                Write-Log ('清理 HidHide 设备项失败（可忽略）：' + $_.Exception.Message) 'WARN'
            }
            try { & $hidHideCli --app-clean 2>$null | Out-Null } catch { }
        }
    } else {
        Write-Log '未安装 HidHide，跳过设备项清理'
    }

    # 4. 删除文件与注册表
    if ($DryRun) {
        Write-Log '[DryRun] 删除 C:\Program Files\vDS'
        Write-Log '[DryRun] 删除 HKLM\Software\vDS'
        Write-Log '[DryRun] 删除 C:\ProgramData\vDS'
        Write-Log '[DryRun] 删除 %LOCALAPPDATA%\DS5Haptics'
        Write-Log '[DryRun] 删除「设置 → 应用」卸载登记项'
        Write-Log '[DryRun] 删除 C:\ProgramData\DS5Haptics'
    } else {
        if (Test-Path -LiteralPath $vdsDir) {
            try { Remove-Item -LiteralPath $vdsDir -Recurse -Force -ErrorAction Stop; Write-Log ('已删除 ' + $vdsDir) }
            catch { Write-Log ('删除 vDS 目录失败：' + $_.Exception.Message) 'WARN' }
        }
        try { Remove-Item -Path 'HKLM:\Software\vDS' -Recurse -Force -ErrorAction SilentlyContinue } catch { }
        if (Test-Path -LiteralPath $vdsDataDir) {
            try { Remove-Item -LiteralPath $vdsDataDir -Recurse -Force -ErrorAction Stop; Write-Log ('已删除 ' + $vdsDataDir) }
            catch { Write-Log ('删除 vDS 数据目录失败：' + $_.Exception.Message) 'WARN' }
        }
        if (Test-Path -LiteralPath $trayDir) {
            try { Remove-Item -LiteralPath $trayDir -Recurse -Force -ErrorAction Stop; Write-Log ('已删除 ' + $trayDir) }
            catch { Write-Log ('删除托盘程序目录失败：' + $_.Exception.Message) 'WARN' }
        }
        try { Remove-Item -Path $uninstallKey -Recurse -Force -ErrorAction SilentlyContinue } catch { }
        try { Remove-Item -LiteralPath (Join-Path $env:ProgramData 'DS5Haptics') -Recurse -Force -ErrorAction SilentlyContinue } catch { }
        Write-Log '已清理程序文件与注册表项'
    }

    Write-Host ''
    Write-Host '  ✔ 卸载完成。' -ForegroundColor Green
    Write-Host '  USB/IP 与 HidHide 驱动已保留（其他软件可能也在使用）。'
    Write-Host '  如需一并移除：设置 → 应用 → 已安装的应用 → 卸载 USBip 和 HidHide。'
    Write-Host '  安装包文件夹现在可以手动删除。'
    Write-Host ''
    Write-Host ('  卸载日志：' + $script:LogPath)
} catch {
    Write-Host ''
    Write-Host ('  卸载出错：' + $_.Exception.Message) -ForegroundColor Red
    $exitCode = 1
}

if (-not $NoPause) {
    Write-Host ''
    Read-Host '按回车键关闭窗口' | Out-Null
}
exit $exitCode