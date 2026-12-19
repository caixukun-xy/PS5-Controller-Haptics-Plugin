# DS5Haptics 一键安装脚本
# 作用：安装 USB/IP + HidHide 依赖 -> 部署 vDS 并打入低延迟补丁 -> 安装托盘程序并设置开机自启
#      -> 自动绑定已配对的蓝牙 DualSense -> 释放安装提示（需要时请用户手动重启）
# 兼容 Windows PowerShell 5.1（Windows 10 1903+ / Windows 11 x64）

[CmdletBinding()]
param(
    [switch]$NoPause,
    [switch]$SkipControllerWait,
    [int]$ControllerWaitSeconds = 120
)

$ErrorActionPreference = 'Stop'
$script:Version = '8.0'
$script:LogPath = $null

function Test-IsAdmin {
    try {
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
        $principal = New-Object Security.Principal.WindowsPrincipal($identity)
        return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    } catch {
        return $false
    }
}

# 先写入日志目录（失败时退回 TEMP）
function Initialize-InstallLog {
    $dataDir = Join-Path $env:ProgramData 'DS5Haptics'
    try {
        New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
        $script:LogPath = Join-Path $dataDir 'install.log'
    } catch {
        $script:LogPath = Join-Path $env:TEMP 'DS5Haptics-install.log'
    }
    try {
        $header = '=== DS5Haptics v' + $script:Version + ' 安装开始 ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ==='
        Set-Content -LiteralPath $script:LogPath -Value $header -Encoding UTF8
    } catch { }
}

function Write-Log {
    param(
        [Parameter(Mandatory = $true)][string]$Message,
        [string]$Level = 'INFO'
    )
    $line = '[' + (Get-Date -Format 'HH:mm:ss') + '][' + $Level + '] ' + $Message
    if ($Level -eq 'ERROR') { Write-Host $Message -ForegroundColor Red }
    elseif ($Level -eq 'WARN') { Write-Host $Message -ForegroundColor Yellow }
    elseif ($Level -eq 'OK') { Write-Host $Message -ForegroundColor Green }
    else { Write-Host $Message }
    if ($script:LogPath) {
        try { Add-Content -LiteralPath $script:LogPath -Value $line -Encoding UTF8 } catch { }
    }
}

function Write-Step {
    param([Parameter(Mandatory = $true)][string]$Text)
    Write-Host ''
    Write-Host ('== ' + $Text + ' ==') -ForegroundColor Cyan
    if ($script:LogPath) {
        try { Add-Content -LiteralPath $script:LogPath -Value ('--- ' + $Text + ' ---') -Encoding UTF8 } catch { }
    }
}

# ---------------- 管理员自提权 ----------------
if (-not (Test-IsAdmin)) {
    Write-Host ''
    Write-Host '  DS5Haptics 一键安装' -ForegroundColor Cyan
    Write-Host '  安装需要管理员权限，正在弹出授权窗口，请点「是」...'
    $forward = @()
    if ($NoPause) { $forward += '-NoPause' }
    if ($SkipControllerWait) { $forward += '-SkipControllerWait' }
    if ($ControllerWaitSeconds -ne 120) { $forward += ('-ControllerWaitSeconds ' + $ControllerWaitSeconds) }
    $argLine = '-NoProfile -ExecutionPolicy Bypass -File "' + $PSCommandPath + '"'
    if ($forward.Count -gt 0) { $argLine = $argLine + ' ' + ($forward -join ' ') }
    try {
        Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argLine | Out-Null
    } catch {
        Write-Host ('  未获得管理员权限：' + $_.Exception.Message) -ForegroundColor Red
        if (-not $NoPause) { Read-Host '按回车键退出' | Out-Null }
        exit 1
    }
    exit 0
}

Initialize-InstallLog

$pkgDir = $PSScriptRoot
if ([string]::IsNullOrEmpty($pkgDir)) { $pkgDir = Split-Path -Parent $MyInvocation.MyCommand.Path }
$filesDir = Join-Path $pkgDir 'files'

$pfRoot = [Environment]::GetEnvironmentVariable('ProgramW6432')
if ([string]::IsNullOrWhiteSpace($pfRoot)) { $pfRoot = $env:ProgramFiles }

$dataDir = Join-Path $env:ProgramData 'DS5Haptics'
$vdsDir = Join-Path $pfRoot 'vDS'
$vdsDataDir = Join-Path $env:ProgramData 'vDS'
$vdsdExe = Join-Path $vdsDir 'vdsd.exe'
$vdsctlExe = Join-Path $vdsDir 'vdsctl.exe'
$trayDir = Join-Path $env:LOCALAPPDATA 'DS5Haptics'
$trayExe = Join-Path $trayDir 'DS5Haptics.exe'
$hidHideCli = Join-Path $pfRoot 'Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe'

$usbipMarker = 'Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{199505b0-b93d-4521-a8c7-897818e0205a}_is1'
$hidHideMarker = 'Registry::HKEY_CLASSES_ROOT\Installer\Dependencies\NSS.Drivers.HidHide.x64'

# ---------------- 依赖安装函数（逻辑参考 vDS 官方 install_dependencies.ps1，MIT） ----------------
function Test-UsbipInstalled {
    if (Test-Path -LiteralPath $usbipMarker) { return $true }
    return (Test-Path -LiteralPath (Join-Path $pfRoot 'USBip\usbip.exe') -PathType Leaf)
}

function Test-HidHideInstalled {
    if (Test-Path -LiteralPath $hidHideMarker) { return $true }
    return (Test-Path -LiteralPath $hidHideCli -PathType Leaf)
}

function Get-LatestReleaseAsset {
    param(
        [Parameter(Mandatory = $true)][string]$Repository,
        [Parameter(Mandatory = $true)][string]$AssetPattern
    )
    $apiUri = 'https://api.github.com/repos/' + $Repository + '/releases/latest'
    $headers = @{
        Accept = 'application/vnd.github+json'
        'X-GitHub-Api-Version' = '2022-11-28'
        'User-Agent' = 'DS5Haptics-Setup'
    }
    $release = Invoke-RestMethod -Uri $apiUri -Headers $headers -TimeoutSec 25
    if ($release.draft -or $release.prerelease) { throw '最新版本不是稳定版' }
    $assets = @($release.assets | Where-Object { $_.name -match $AssetPattern })
    if ($assets.Count -ne 1) { throw ('未找到唯一的 x64 安装包（找到 ' + $assets.Count + ' 个）') }
    $asset = $assets[0]
    $prefix = 'https://github.com/' + $Repository + '/releases/download/'
    if (-not $asset.browser_download_url.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw '下载地址不是预期仓库'
    }
    return $asset
}

function Save-FileFromUrl {
    param(
        [Parameter(Mandatory = $true)][string]$Url,
        [Parameter(Mandatory = $true)][string]$Destination,
        [Parameter(Mandatory = $true)][string]$Label
    )
    Write-Log ('  正在下载 ' + $Label + ' ...')
    $request = [System.Net.HttpWebRequest]::Create($Url)
    $request.AllowAutoRedirect = $true
    $request.UserAgent = 'DS5Haptics-Setup'
    $request.Timeout = 30000
    $response = $null
    $inputStream = $null
    $outputStream = $null
    try {
        $response = $request.GetResponse()
        if ($response.ResponseUri.Scheme -ne 'https') { throw '下载被重定向到非 HTTPS 地址' }
        $total = $response.ContentLength
        $inputStream = $response.GetResponseStream()
        $outputStream = [System.IO.File]::Create($Destination)
        $buffer = New-Object byte[] 65536
        [long]$done = 0
        $lastShown = -25
        while (($read = $inputStream.Read($buffer, 0, $buffer.Length)) -gt 0) {
            $outputStream.Write($buffer, 0, $read)
            $done += $read
            if ($total -gt 0) {
                $pct = [int][Math]::Floor($done * 100 / $total)
                if ($pct -ge ($lastShown + 25) -or $pct -eq 100) {
                    Write-Log ('    已下载 ' + $pct + '% (' + [Math]::Round($done / 1MB, 1) + ' / ' + [Math]::Round($total / 1MB, 1) + ' MB)')
                    $lastShown = $pct
                }
            }
        }
    } finally {
        if ($outputStream) { $outputStream.Dispose() }
        if ($inputStream) { $inputStream.Dispose() }
        if ($response) { $response.Dispose() }
    }
}

function Assert-AuthenticodeSignature {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Label
    )
    $sig = Get-AuthenticodeSignature -LiteralPath $Path
    if ($sig.Status -ne [System.Management.Automation.SignatureStatus]::Valid) {
        throw ($Label + ' 数字签名校验失败：' + $sig.Status)
    }
    if (-not $sig.SignerCertificate) { throw ($Label + ' 缺少签名证书') }
    Write-Log ('  已校验数字签名：' + $sig.SignerCertificate.Subject)
}

function Install-Dependency {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string]$Repository,
        [Parameter(Mandatory = $true)][string]$AssetPattern,
        [Parameter(Mandatory = $true)][string]$FallbackUrl,
        [Parameter(Mandatory = $true)][string]$FileName,
        [Parameter(Mandatory = $true)][string[]]$InstallArgs,
        [Parameter(Mandatory = $true)][scriptblock]$IsInstalled
    )
    if (& $IsInstalled) {
        Write-Log ($Name + ' 已安装，跳过')
        return $false
    }
    $downloadDir = Join-Path $env:TEMP 'DS5Haptics-Setup'
    New-Item -ItemType Directory -Force -Path $downloadDir | Out-Null
    $dest = Join-Path $downloadDir $FileName
    if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Force }

    $url = $null
    $digest = $null
    try {
        $asset = Get-LatestReleaseAsset -Repository $Repository -AssetPattern $AssetPattern
        $url = $asset.browser_download_url
        $digestProp = $asset.PSObject.Properties['digest']
        if ($digestProp -and $digestProp.Value -and ($digestProp.Value -match '^sha256:([0-9a-fA-F]{64})$')) {
            $digest = $Matches[1]
        }
        Write-Log ($Name + ' 最新版本：' + $asset.name)
    } catch {
        Write-Log ($Name + ' 查询最新版失败（' + $_.Exception.Message + '），改用固定版本地址') 'WARN'
        $url = $FallbackUrl
    }

    Save-FileFromUrl -Url $url -Destination $dest -Label $Name

    if ($digest) {
        $actual = (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash
        if ($actual -ne $digest.ToUpperInvariant()) { throw ($Name + ' 安装包 SHA-256 校验失败') }
        Write-Log '  SHA-256 校验通过'
    }
    Assert-AuthenticodeSignature -Path $dest -Label $Name

    Write-Log ('  正在静默安装 ' + $Name + '（可能需要约一分钟）...')
    $proc = Start-Process -FilePath $dest -ArgumentList $InstallArgs -Wait -PassThru
    Write-Log ($Name + ' 安装程序退出码：' + $proc.ExitCode)
    if ($proc.ExitCode -notin @(0, 3010, 1641)) {
        throw ($Name + ' 安装失败（退出码 ' + $proc.ExitCode + '）')
    }
    return ($proc.ExitCode -in @(3010, 1641))
}

# ---------------- vDSctl 辅助函数 ----------------
function Invoke-Vdsctl {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)
    if (-not (Test-Path -LiteralPath $vdsctlExe)) { return @{ Code = -1; Output = '' } }
    $raw = & $vdsctlExe @Arguments 2>$null
    $code = $LASTEXITCODE
    $text = ($raw | Out-String)
    return @{ Code = $code; Output = $text }
}

function Wait-VdsPipe {
    param([int]$Seconds = 12)
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        $r = Invoke-Vdsctl -Arguments @('list')
        if ($r.Code -eq 0) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return $false
}

function Get-RegisteredControllers {
    $r = Invoke-Vdsctl -Arguments @('list')
    $list = @()
    if ($r.Code -ne 0) { return $list }
    foreach ($line in ($r.Output -split "`r?`n")) {
        if ($line -match '"address":"([^"]+)"') {
            $addr = $Matches[1]
            $connected = ($line -match '"connected":true')
            $list += New-Object psobject -Property @{ Address = $addr; Connected = $connected }
        }
    }
    return $list
}

function Get-VdsTargets {
    $r = Invoke-Vdsctl -Arguments @('list-targets')
    $list = @()
    if ($r.Code -ne 0) { return $list }
    foreach ($line in ($r.Output -split "`r?`n")) {
        if ($line -match '"address":"([^"]+)"') {
            $addr = $Matches[1]
            $nm = ''
            if ($line -match '"name":"([^"]*)"') { $nm = $Matches[1] }
            $online = ($line -match '"online":true')
            $registered = ($line -match '"registered":true')
            $list += New-Object psobject -Property @{ Address = $addr; Name = $nm; Online = $online; Registered = $registered }
        }
    }
    return $list
}

function Get-PairedControllersFromRegistry {
    $root = 'HKLM:\SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices'
    $found = @()
    try {
        $children = @(Get-ChildItem -LiteralPath $root -ErrorAction Stop)
    } catch { return $found }
    foreach ($child in $children) {
        $key = $child.PSChildName
        if ($key -notmatch '^[0-9a-fA-F]{12}$') { continue }
        $nameVal = $null
        try { $nameVal = (Get-ItemProperty -LiteralPath $child.PSPath -Name 'Name' -ErrorAction Stop).Name } catch { }
        $name = ''
        if ($nameVal -is [byte[]]) {
            $name = ([System.Text.Encoding]::UTF8.GetString($nameVal)).TrimEnd([char]0)
        } elseif ($null -ne $nameVal) {
            $name = [string]$nameVal
        }
        if ($name -match 'DualSense') {
            $hex = $key.ToLowerInvariant()
            $addr = $hex.Substring(0, 2) + ':' + $hex.Substring(2, 2) + ':' + $hex.Substring(4, 2) + ':' + $hex.Substring(6, 2) + ':' + $hex.Substring(8, 2) + ':' + $hex.Substring(10, 2)
            $profile = 'ds5'
            if ($name -match 'Edge') { $profile = 'dse' }
            $found += New-Object psobject -Property @{ Address = $addr; Name = $name; Profile = $profile }
        }
    }
    return $found
}

# ---------------- 主流程 ----------------
$exitCode = 0
try {
    Write-Host ''
    Write-Host '  ============================================' -ForegroundColor Cyan
    Write-Host '   DS5Haptics v8.0 一键安装' -ForegroundColor Cyan
    Write-Host '   PS5 DualSense 蓝牙原生触觉（无需插线）' -ForegroundColor Cyan
    Write-Host '  ============================================' -ForegroundColor Cyan
    Write-Log ('安装包目录：' + $pkgDir)

    if (-not [Environment]::Is64BitOperatingSystem) { throw '仅支持 64 位 Windows' }
    if ([Environment]::OSVersion.Version -lt [Version]'10.0.18362') { throw '需要 Windows 10 1903 或更高版本' }

    $requiredFiles = @('DS5Haptics.exe', 'vdsd.exe.orig', 'vdsctl.exe', 'opus.dll')
    foreach ($f in $requiredFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $filesDir $f) -PathType Leaf)) {
            throw ('安装包不完整：缺少 files\' + $f + '，请把压缩包完整解压后再运行')
        }
    }
    if (-not (Test-Path -LiteralPath (Join-Path $pkgDir 'uninstall.ps1') -PathType Leaf)) {
        throw '安装包不完整：缺少 uninstall.ps1'
    }

    # 1. 依赖驱动
    Write-Step '1/5 检查并安装依赖驱动（USB/IP + HidHide）'
    $needReboot = $false
    if ([Environment]::GetEnvironmentVariable('ProgramW6432') -eq $null -and -not [Environment]::Is64BitProcess) {
        Write-Log '提示：当前是 32 位 PowerShell 进程，仍将按 64 位 Program Files 路径安装' 'WARN'
    }
    $r = Install-Dependency -Name 'USB/IP' `
        -Repository 'vadimgrn/usbip-win2' `
        -AssetPattern '^USBip-[0-9]+(\.[0-9]+){3}-x64\.exe$' `
        -FallbackUrl 'https://github.com/vadimgrn/usbip-win2/releases/download/v.0.9.8.1/USBip-0.9.8.1-x64.exe' `
        -FileName 'usbip-win2-installer.exe' `
        -InstallArgs @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/RESTARTEXITCODE=3010', '/SP-') `
        -IsInstalled { Test-UsbipInstalled }
    if ($r) { $needReboot = $true }

    $r = Install-Dependency -Name 'HidHide' `
        -Repository 'nefarius/HidHide' `
        -AssetPattern '^HidHide_[0-9]+(\.[0-9]+){2}_x64\.exe$' `
        -FallbackUrl 'https://github.com/nefarius/HidHide/releases/download/v1.5.230.0/HidHide_1.5.230_x64.exe' `
        -FileName 'hidhide-installer.exe' `
        -InstallArgs @('/exenoui', '/qn', 'REBOOT=ReallySuppress') `
        -IsInstalled { Test-HidHideInstalled }
    if ($r) { $needReboot = $true }

    # 2. vDS 文件 + 低延迟补丁 + 服务
    Write-Step '2/5 部署虚拟有线手柄桥接（vDS）'
    New-Item -ItemType Directory -Force -Path $vdsDir | Out-Null
    foreach ($name in @('vdsctl.exe', 'opus.dll')) {
        $dst = Join-Path $vdsDir $name
        if (-not (Test-Path -LiteralPath $dst -PathType Leaf)) {
            Copy-Item -LiteralPath (Join-Path $filesDir $name) -Destination $dst -Force
            Write-Log ('已复制 ' + $name)
        }
    }
    if (-not (Test-Path -LiteralPath $vdsdExe -PathType Leaf)) {
        Copy-Item -LiteralPath (Join-Path $filesDir 'vdsd.exe.orig') -Destination $vdsdExe -Force
        Copy-Item -LiteralPath (Join-Path $filesDir 'vdsd.exe.orig') -Destination (Join-Path $vdsDir 'vdsd.exe.orig') -Force
        Write-Log '已复制 vdsd.exe（vDS 0.4.0-rc1）'
    }

    # 低延迟补丁：把 vdsd.exe 里预缓冲块数 24(0x18) 改为 8(0x08)
    $patchOffset = 0x9C21
    try {
        $bytes = [System.IO.File]::ReadAllBytes($vdsdExe)
        if ($bytes.Length -le ($patchOffset + 8)) {
            Write-Log 'vdsd.exe 文件长度异常，跳过低延迟补丁' 'WARN'
        } elseif ($bytes[0x9C1E] -ne 0x49 -or $bytes[0x9C1F] -ne 0x83 -or $bytes[0x9C20] -ne 0xF8) {
            Write-Log '检测到不同版本的 vdsd.exe，跳过低延迟补丁（原生触觉仍可用，仅延迟略高）' 'WARN'
        } elseif ($bytes[$patchOffset] -eq 0x08) {
            Write-Log '低延迟补丁已生效（预缓冲 8 块，首包约 65~79ms）'
        } elseif ($bytes[$patchOffset] -eq 0x18) {
            $origBak = Join-Path $vdsDir 'vdsd.exe.orig'
            if (-not (Test-Path -LiteralPath $origBak -PathType Leaf)) {
                Copy-Item -LiteralPath $vdsdExe -Destination $origBak -Force
            }
            $svcNow = Get-Service -Name 'vdsd' -ErrorAction SilentlyContinue
            if ($svcNow -and $svcNow.Status -ne 'Stopped') {
                Stop-Service -Name 'vdsd' -Force -ErrorAction Stop
                (Get-Service -Name 'vdsd').WaitForStatus('Stopped', [TimeSpan]::FromSeconds(15))
            }
            $bytes[$patchOffset] = 0x08
            [System.IO.File]::WriteAllBytes($vdsdExe, $bytes)
            Write-Log '已打上低延迟补丁（预缓冲 24 → 8 块，首包约省 175ms）'
        } else {
            Write-Log ('vdsd.exe 补丁位置字节未知（0x' + $bytes[$patchOffset].ToString('X2') + '），跳过低延迟补丁') 'WARN'
        }
    } catch {
        Write-Log ('低延迟补丁处理失败（不影响继续安装）：' + $_.Exception.Message) 'WARN'
    }

    # 写入安装路径注册表（托盘程序按此查找 vdsctl）
    New-Item -Path 'HKLM:\Software\vDS\Setup' -Force | Out-Null
    Set-ItemProperty -Path 'HKLM:\Software\vDS\Setup' -Name 'InstallDir' -Value ($vdsDir + '\')

    function Invoke-ScExe {
        param([Parameter(Mandatory = $true)][string[]]$ScArguments)
        $out = & sc.exe @ScArguments 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0) { throw ('sc.exe 操作失败：' + $out.Trim()) }
    }

    $binQuoted = '"' + $vdsdExe + '"'
    $svcObj = Get-Service -Name 'vdsd' -ErrorAction SilentlyContinue
    if (-not $svcObj) {
        Invoke-ScExe -ScArguments @('create', 'vdsd', 'binPath=', $binQuoted, 'start=', 'auto', 'DisplayName=', 'vDS Daemon')
        Write-Log '已注册 vdsd 系统服务（开机自启）'
    } else {
        Invoke-ScExe -ScArguments @('config', 'vdsd', 'binPath=', $binQuoted, 'start=', 'auto', 'DisplayName=', 'vDS Daemon')
        Write-Log '已确认 vdsd 系统服务配置（开机自启）'
    }
    Invoke-ScExe -ScArguments @('description', 'vdsd', 'vDS userspace daemon')

    try {
        $svcObj = Get-Service -Name 'vdsd'
        if ($svcObj.Status -ne 'Running') {
            try {
                Start-Service -Name 'vdsd' -ErrorAction Stop
            } catch {
                Start-Sleep -Seconds 1
                Start-Service -Name 'vdsd' -ErrorAction Stop
            }
        }
        Write-Log ('vdsd 服务状态：' + (Get-Service -Name 'vdsd').Status)
    } catch {
        Write-Log ('vdsd 服务启动失败（新装驱动时通常重启后才会生效）：' + $_.Exception.Message) 'WARN'
    }

    # 3. 托盘程序 + 开机自启
    Write-Step '3/5 安装托盘程序与开机自启'
    $oldTray = @(Get-Process -Name 'DS5Haptics' -ErrorAction SilentlyContinue)
    foreach ($p in $oldTray) {
        try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { }
    }
    if ($oldTray.Count -gt 0) { Start-Sleep -Milliseconds 400 }

    New-Item -ItemType Directory -Force -Path $trayDir | Out-Null
    Copy-Item -LiteralPath (Join-Path $filesDir 'DS5Haptics.exe') -Destination $trayExe -Force
    Write-Log ('已安装托盘程序：' + $trayExe)

    $cfgPath = Join-Path $trayDir 'config.ini'
    if (-not (Test-Path -LiteralPath $cfgPath -PathType Leaf)) {
        $cfgText = "autostart=1`r`nlight_mode=battery`r`nlight_color=A050FF`r`nui_theme=dark`r`nhaptic_mode=native`r`n"
        [System.IO.File]::WriteAllText($cfgPath, $cfgText, (New-Object System.Text.UTF8Encoding($false)))
        Write-Log '已写入默认配置（原生触觉 / 电量灯条 / 深色界面 / 开机自启）'
    } else {
        Write-Log '保留已有配置（不覆盖灯光、主题、震动模式等设置）'
    }

    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    New-Item -Path $runKey -Force | Out-Null
    Set-ItemProperty -Path $runKey -Name 'DS5BluetoothHaptics' -Value ('"' + $trayExe + '"')
    Write-Log '已设置开机自动启动（HKCU Run -> DS5BluetoothHaptics）'

    # 复制卸载脚本与图标，并注册到「设置 → 应用」
    Copy-Item -LiteralPath (Join-Path $pkgDir 'uninstall.ps1') -Destination (Join-Path $dataDir 'uninstall.ps1') -Force
    $iconSrc = Join-Path $filesDir 'app.ico'
    $iconDst = Join-Path $dataDir 'app.ico'
    if (Test-Path -LiteralPath $iconSrc -PathType Leaf) {
        Copy-Item -LiteralPath $iconSrc -Destination $iconDst -Force
    }
    $arpKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\DS5Haptics'
    New-Item -Path $arpKey -Force | Out-Null
    Set-ItemProperty -Path $arpKey -Name 'DisplayName' -Value 'DS5Haptics'
    Set-ItemProperty -Path $arpKey -Name 'DisplayVersion' -Value $script:Version
    Set-ItemProperty -Path $arpKey -Name 'Publisher' -Value 'DS5Haptics (Open Source)'
    $uninstPs1 = Join-Path $dataDir 'uninstall.ps1'
    Set-ItemProperty -Path $arpKey -Name 'UninstallString' -Value ('powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + $uninstPs1 + '"')
    Set-ItemProperty -Path $arpKey -Name 'NoModify' -Value 1 -Type DWord
    Set-ItemProperty -Path $arpKey -Name 'NoRepair' -Value 1 -Type DWord
    if (Test-Path -LiteralPath $iconDst -PathType Leaf) {
        Set-ItemProperty -Path $arpKey -Name 'DisplayIcon' -Value $iconDst
    }

    # 4. 绑定蓝牙手柄
    Write-Step '4/5 绑定蓝牙 DualSense 手柄'
    $attached = $false
    $pipeOk = Wait-VdsPipe -Seconds 15
    if ($pipeOk) {
        $existing = @(Get-RegisteredControllers)
        if ($existing.Count -gt 0) {
            $addrText = ($existing | ForEach-Object { $_.Address }) -join ', '
            Write-Log ('已绑定手柄：' + $addrText)
            $attached = $true
        } else {
            $targets = @()
            while ($true) {
                $targets = @(Get-VdsTargets)
                if ($targets.Count -gt 0) { break }
                if ($SkipControllerWait -or $NoPause) {
                    Write-Log '未发现已配对的 DualSense，跳过自动绑定' 'WARN'
                    break
                }
                Write-Host ''
                Write-Host '  [需要配对] 还没有发现已配对的 DualSense 手柄。' -ForegroundColor Yellow
                Write-Host '  请先通过蓝牙连接手柄：'
                Write-Host '    1) 手柄关机时，同时按住 PS 键 + 创建键(Share) 约 3 秒，灯条快速闪烁'
                Write-Host '    2) Windows 设置 → 蓝牙和设备 → 添加设备 → 蓝牙 → 选 DualSense Wireless Controller'
                $ans = Read-Host '  配对完成后按回车重试（输入 S 跳过）'
                if ($ans -match '^[Ss]') {
                    Write-Log '已跳过手柄绑定（之后可运行「添加手柄.bat」）' 'WARN'
                    break
                }
            }
            if ($targets.Count -gt 0) {
                $pick = $targets[0]
                foreach ($t in $targets) {
                    if ($t.Online) { $pick = $t; break }
                }
                $profile = 'ds5'
                if ($pick.Name -match 'Edge') { $profile = 'dse' }
                Write-Log ('发现手柄：' + $pick.Name + '（' + $pick.Address + '，配置 ' + $profile + '）')
                $res = Invoke-Vdsctl -Arguments @('attach', $pick.Address, '--profile', $profile)
                if ($res.Output -match '"OK":true') {
                    Write-Log ('已绑定手柄：' + $pick.Address)
                    $attached = $true
                } else {
                    Write-Log ('绑定命令返回失败：' + $res.Output.Trim()) 'WARN'
                }
            }
        }
    } else {
        Write-Log 'vDS 控制管道暂时不可用（新装驱动后常见，重启后才生效）' 'WARN'
    }

    if (-not $attached) {
        $dbPath = Join-Path $vdsDataDir 'vdsd.db'
        $dbExists = $false
        if (Test-Path -LiteralPath $dbPath -PathType Leaf) {
            $dbExists = ((Get-Item -LiteralPath $dbPath).Length -gt 2)
        }
        if ($dbExists) {
            Write-Log '检测到已有手柄绑定配置（vdsd.db），重启后自动生效'
            $attached = $true
        } else {
            $paired = @(Get-PairedControllersFromRegistry)
            if ($paired.Count -gt 0) {
                $pick = $paired[0]
                try {
                    $svcTmp = Get-Service -Name 'vdsd' -ErrorAction SilentlyContinue
                    if ($svcTmp -and $svcTmp.Status -ne 'Stopped') {
                        Stop-Service -Name 'vdsd' -Force -ErrorAction SilentlyContinue
                        Start-Sleep -Milliseconds 500
                    }
                    New-Item -ItemType Directory -Force -Path $vdsDataDir | Out-Null
                    $jsonLine = '{"address":"' + $pick.Address + '","profile":"' + $pick.Profile + '","ports":[]}' + "`n"
                    [System.IO.File]::WriteAllText($dbPath, $jsonLine, (New-Object System.Text.UTF8Encoding($false)))
                    Write-Log ('已根据 Windows 配对记录写入绑定：' + $pick.Name + '（' + $pick.Address + '），重启后自动连接')
                    $attached = $true
                    try { Start-Service -Name 'vdsd' -ErrorAction SilentlyContinue } catch { }
                } catch {
                    Write-Log ('写入绑定配置失败：' + $_.Exception.Message) 'WARN'
                }
            } elseif (-not $SkipControllerWait -and -not $NoPause) {
                Write-Host ''
                Write-Host '  提示：暂未找到已配对的 DualSense。' -ForegroundColor Yellow
                Write-Host '  请先在 Windows 蓝牙设置里配对，然后运行安装包里的「添加手柄.bat」。'
            }
        }
    }

    # 5. 启动托盘（需要重启时不提前启动；重启后自启会处理）
    Write-Step '5/5 完成'
    if (-not $needReboot) {
        try {
            Start-Process -FilePath 'explorer.exe' -ArgumentList ('"' + $trayExe + '"') | Out-Null
            Write-Log '已启动托盘程序 DS5Haptics'
        } catch {
            try { Start-Process -FilePath $trayExe | Out-Null } catch { }
        }
        Start-Sleep -Milliseconds 800
    }

    if ($needReboot) {
        Write-Host ''
        Write-Host '  ✔ 安装完成！还差最后一步：请手动重启电脑。' -ForegroundColor Green
        Write-Host '    （USB/IP 与 HidHide 驱动首次安装需要重启后才会挂载生效）'
        Write-Host '    重启后无需任何设置：vDS 服务和托盘程序都会开机自启；'
        Write-Host '    按 PS 键连上蓝牙，约 1 秒后托盘显示「原生触觉」即可进游戏。'
        if (-not $attached) {
            Write-Host '    注意：手柄尚未绑定，重启后请运行安装包里的「添加手柄.bat」。' -ForegroundColor Yellow
        }
    } else {
        Write-Host ''
        Write-Host '  ✔ 安装完成，无需重启，托盘程序已启动。' -ForegroundColor Green
        Write-Host '    右键任务栏托盘图标：可看电量、切原生/适配模式、调灯光与主题。'
    }
    Write-Host ''
    Write-Host ('  安装日志：' + $script:LogPath)
} catch {
    Write-Host ''
    Write-Host ('  安装失败：' + $_.Exception.Message) -ForegroundColor Red
    if ($script:LogPath) {
        try { Add-Content -LiteralPath $script:LogPath -Value ('[ERROR] ' + $_.Exception.Message) -Encoding UTF8 } catch { }
        Write-Host ('  详细日志：' + $script:LogPath) -ForegroundColor Yellow
    }
    $exitCode = 1
}

if (-not $NoPause) {
    Write-Host ''
    Read-Host '按回车键关闭窗口' | Out-Null
}
exit $exitCode