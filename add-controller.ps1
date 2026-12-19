# DS5Haptics 添加/切换手柄脚本
# 已配对新的 DualSense（或之前跳过了绑定）时运行：列出已配对的蓝牙 DualSense 并绑定到 vDS。

[CmdletBinding()]
param(
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'

function Test-IsAdmin {
    try {
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
        $principal = New-Object Security.Principal.WindowsPrincipal($identity)
        return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    } catch {
        return $false
    }
}

if (-not (Test-IsAdmin)) {
    Write-Host ''
    Write-Host '  添加手柄需要管理员权限，正在弹出授权窗口，请点「是」...'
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

$pfRoot = [Environment]::GetEnvironmentVariable('ProgramW6432')
if ([string]::IsNullOrWhiteSpace($pfRoot)) { $pfRoot = $env:ProgramFiles }
$vdsctlExe = Join-Path $pfRoot 'vDS\vdsctl.exe'

function Invoke-Vdsctl {
    param([string[]]$Arguments)
    $raw = & $vdsctlExe @Arguments 2>$null
    $code = $LASTEXITCODE
    return @{ Code = $code; Output = ($raw | Out-String) }
}

$exitCode = 0
try {
    Write-Host ''
    Write-Host '  DS5Haptics - 添加 / 切换蓝牙 DualSense 手柄' -ForegroundColor Cyan
    if (-not (Test-Path -LiteralPath $vdsctlExe -PathType Leaf)) {
        throw '没有找到 vDS，请先运行「一键安装.bat」'
    }

    $svc = Get-Service -Name 'vdsd' -ErrorAction SilentlyContinue
    if (-not $svc) { throw 'vdsd 服务不存在，请重新运行「一键安装.bat」' }
    if ($svc.Status -ne 'Running') {
        Start-Service -Name 'vdsd' -ErrorAction Stop
        (Get-Service -Name 'vdsd').WaitForStatus('Running', [TimeSpan]::FromSeconds(10))
    }

    $ready = $false
    for ($i = 0; $i -lt 24; $i++) {
        $r = Invoke-Vdsctl -Arguments @('list')
        if ($r.Code -eq 0) { $ready = $true; break }
        Start-Sleep -Milliseconds 500
    }
    if (-not $ready) { throw '连不上 vdsd 控制管道，请重启电脑后再试' }

    $existing = @()
    $lr = Invoke-Vdsctl -Arguments @('list')
    foreach ($line in ($lr.Output -split "`r?`n")) {
        if ($line -match '"address":"([^"]+)"') {
            $existing += [pscustomobject]@{ Address = $Matches[1] }
        }
    }
    if ($existing.Count -gt 0) {
        Write-Host ('  当前已绑定：' + (($existing | ForEach-Object { $_.Address }) -join ', ')) -ForegroundColor Green
        Write-Host '  如果要换一只新手柄，直接继续绑定即可（多只手柄可分别连接）。'
    }

    $targets = @()
    while ($true) {
        $r = Invoke-Vdsctl -Arguments @('list-targets')
        $targets = @()
        if ($r.Code -eq 0) {
            foreach ($line in ($r.Output -split "`r?`n")) {
                if ($line -match '"address":"([^"]+)"') {
                    $addr = $Matches[1]
                    $nm = ''
                    if ($line -match '"name":"([^"]*)"') { $nm = $Matches[1] }
                    $online = ($line -match '"online":true')
                    $targets += [pscustomobject]@{ Address = $addr; Name = $nm; Online = $online }
                }
            }
        }
        if ($targets.Count -gt 0) { break }
        Write-Host ''
        Write-Host '  没有发现已配对的 DualSense。' -ForegroundColor Yellow
        Write-Host '  请先按住手柄 PS + 创建键(Share) 约 3 秒，在 Windows 蓝牙设置里完成配对。'
        $ans = Read-Host '  配对后按回车重试（输入 S 退出）'
        if ($ans -match '^[Ss]') { throw '已取消' }
    }

    $pick = $targets[0]
    foreach ($t in $targets) { if ($t.Online) { $pick = $t; break } }
    $profile = 'ds5'
    if ($pick.Name -match 'Edge') { $profile = 'dse' }

    $already = $false
    foreach ($e in $existing) { if ($e.Address -eq $pick.Address) { $already = $true } }
    if ($already) {
        Write-Host ('  这只手柄已经绑定过了：' + $pick.Address) -ForegroundColor Green
    } else {
        Write-Host ('  正在绑定：' + $pick.Name + '（' + $pick.Address + '，' + $profile + '）')
        $res = Invoke-Vdsctl -Arguments @('attach', $pick.Address, '--profile', $profile)
        if ($res.Output -match '"OK":true') {
            Write-Host ('  ✔ 已绑定：' + $pick.Address) -ForegroundColor Green
        } else {
            throw ('绑定失败：' + $res.Output.Trim())
        }
    }
    Write-Host '  右键任务栏托盘图标 →「重新检测连接」即可立即使用。'
} catch {
    Write-Host ('  操作失败：' + $_.Exception.Message) -ForegroundColor Red
    $exitCode = 1
}

if (-not $NoPause) {
    Write-Host ''
    Read-Host '按回车键关闭窗口' | Out-Null
}
exit $exitCode