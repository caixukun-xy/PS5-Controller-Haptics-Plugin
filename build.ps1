# 用 .NET Framework 自带的 C# 编译器构建（无需安装 SDK）
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$out = Join-Path $root "DS5Haptics.exe"
$src = Get-ChildItem (Join-Path $root "src") -Filter *.cs | ForEach-Object { $_.FullName }

$icon = Join-Path $root "app.ico"
$manifest = Join-Path $root "app.manifest"
& $csc /nologo /target:winexe /optimize+ /platform:x64 /warn:4 /win32icon:$icon /win32manifest:$manifest `
    /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.ServiceProcess.dll `
    /out:$out $src
if ($LASTEXITCODE -ne 0) { throw "编译失败 ($LASTEXITCODE)" }
"OK: $out  ($([math]::Round((Get-Item $out).Length/1kb,1)) KB)"