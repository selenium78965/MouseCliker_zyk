# 重新编译「鼠标连点器.exe」
# 只用 Windows 自带的 .NET Framework 编译器，不需要安装 .NET SDK

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) {
    throw "找不到 .NET Framework 编译器 csc.exe，请确认系统已启用 .NET Framework 4.x"
}

$exe = Join-Path $root "鼠标连点器.exe"

Get-Process -Name "鼠标连点器" -ErrorAction SilentlyContinue | Stop-Process -Force

& $csc /nologo /target:winexe /codepage:65001 /optimize+ /platform:anycpu `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "/win32icon:$root\app.ico" "/out:$exe" "$root\MouseClicker.cs"

if ($LASTEXITCODE -ne 0) {
    throw "编译失败（csc exit $LASTEXITCODE）"
}

Write-Host "已生成：$exe"
