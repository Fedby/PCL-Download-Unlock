param(
    [string]$PclPath = ""
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

$exePath = $null
if (-not [string]::IsNullOrWhiteSpace($PclPath)) {
    $p = $PclPath.Trim('"')
    if (Test-Path -LiteralPath $p -PathType Leaf) { $exePath = (Resolve-Path -LiteralPath $p).Path }
    elseif (Test-Path -LiteralPath $p -PathType Container) {
        $cand = Get-ChildItem -LiteralPath $p -Filter *.exe -File |
            Where-Object { $_.Name -like "*Plain Craft Launcher*" } |
            Sort-Object Length -Descending | Select-Object -First 1
        if ($cand) { $exePath = $cand.FullName }
    }
} else {
    $inputPath = Read-Host "请输入 PCL2 所在文件夹路径（或把 Plain Craft Launcher 2.exe 拖进本窗口）"
    $p = $inputPath.Trim().Trim('"')
    if (Test-Path -LiteralPath $p -PathType Leaf) { $exePath = (Resolve-Path -LiteralPath $p).Path }
    elseif (Test-Path -LiteralPath $p -PathType Container) {
        $cand = Get-ChildItem -LiteralPath $p -Filter *.exe -File |
            Where-Object { $_.Name -like "*Plain Craft Launcher*" } |
            Sort-Object Length -Descending | Select-Object -First 1
        if ($cand) { $exePath = $cand.FullName }
    }
}

if (-not $exePath) {
    Write-Host "[X] 未找到 Plain Craft Launcher 2.exe。" -ForegroundColor Red
    exit 1
}

$pclDir = Split-Path -Parent $exePath
$cfgPath = $exePath + ".config"
$bak = $cfgPath + ".pclunlock.bak"

if (Test-Path -LiteralPath $bak) {
    Move-Item -LiteralPath $bak -Destination $cfgPath -Force
    Write-Host "[*] 已从备份还原原有 .exe.config"
} elseif (Test-Path -LiteralPath $cfgPath) {
    Remove-Item -LiteralPath $cfgPath -Force
    Write-Host "[*] 已删除插件生成的 .exe.config"
}

$dll = Join-Path $pclDir "PCLUnlock.dll"
if (Test-Path -LiteralPath $dll) { Remove-Item -LiteralPath $dll -Force; Write-Host "[*] 已删除 PCLUnlock.dll" }

$log = Join-Path $pclDir "PCL\pclunlock.log"
if (Test-Path -LiteralPath $log) { Remove-Item -LiteralPath $log -Force -ErrorAction SilentlyContinue }

Write-Host "[OK] 已卸载 PCL 下载解锁插件。" -ForegroundColor Green