param(
    [string]$PclPath = ""
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

function Write-Step($msg) { Write-Host ("[*] " + $msg) }

# 1) 找到 PCL2 目录与主程序 exe
$exePath = $null
if (-not [string]::IsNullOrWhiteSpace($PclPath)) {
    $p = $PclPath.Trim('"')
    if (Test-Path -LiteralPath $p -PathType Leaf) {
        $exePath = (Resolve-Path -LiteralPath $p).Path
    } elseif (Test-Path -LiteralPath $p -PathType Container) {
        $cand = Get-ChildItem -LiteralPath $p -Filter *.exe -File |
            Where-Object { $_.Name -like "*Plain Craft Launcher*" } |
            Sort-Object Length -Descending | Select-Object -First 1
        if ($cand) { $exePath = $cand.FullName }
    }
} else {
    # 没给参数：如果安装包本身就在 PCL2 目录里就直接用当前目录，否则询问
    $cand = Get-ChildItem -LiteralPath $here -Filter *.exe -File |
        Where-Object { $_.Name -like "*Plain Craft Launcher*" } |
        Sort-Object Length -Descending | Select-Object -First 1
    if ($cand) {
        $exePath = $cand.FullName
    } else {
        $inputPath = Read-Host "请输入 PCL2 所在文件夹路径（或把 Plain Craft Launcher 2.exe 拖进本窗口）"
        $p = $inputPath.Trim().Trim('"')
        if (Test-Path -LiteralPath $p -PathType Leaf) {
            $exePath = (Resolve-Path -LiteralPath $p).Path
        } elseif (Test-Path -LiteralPath $p -PathType Container) {
            $cand = Get-ChildItem -LiteralPath $p -Filter *.exe -File |
                Where-Object { $_.Name -like "*Plain Craft Launcher*" } |
                Sort-Object Length -Descending | Select-Object -First 1
            if ($cand) { $exePath = $cand.FullName }
        }
    }
}

if (-not $exePath) {
    Write-Host "[X] 未找到 Plain Craft Launcher 2.exe，请把 PCL2 主程序 exe 拖进来，或传入 PCL2 文件夹路径。" -ForegroundColor Red
    exit 1
}

$pclDir = Split-Path -Parent $exePath
Write-Step ("PCL2 目录：" + $pclDir)
Write-Step ("主程序：" + (Split-Path -Leaf $exePath))

# 2) 复制解锁插件 DLL
$dllSrc = Join-Path $here "PCLUnlock.dll"
if (-not (Test-Path -LiteralPath $dllSrc)) {
    Write-Host "[X] 缺少 PCLUnlock.dll（应与本脚本同目录）。" -ForegroundColor Red
    exit 1
}
Copy-Item -LiteralPath $dllSrc -Destination (Join-Path $pclDir "PCLUnlock.dll") -Force
Write-Step "已复制 PCLUnlock.dll"

# 3) 生成/更新 <exe>.config：AppDomainManager 注入 + 长路径开关
$cfgPath = $exePath + ".config"
$hadExisting = Test-Path -LiteralPath $cfgPath
if ($hadExisting) {
    $bak = $cfgPath + ".pclunlock.bak"
    if (-not (Test-Path -LiteralPath $bak)) { Copy-Item -LiteralPath $cfgPath -Destination $bak -Force }
}

[xml]$doc = $null
if ($hadExisting) {
    try { $doc = New-Object System.Xml.XmlDocument; $doc.PreserveWhitespace = $false; $doc.Load($cfgPath) } catch { $doc = $null }
}
if ($doc -eq $null -or $doc.DocumentElement -eq $null) {
    $doc = New-Object System.Xml.XmlDocument
    $null = $doc.CreateXmlDeclaration("1.0", "utf-8", $null)
    $root = $doc.CreateElement("configuration")
    $doc.AppendChild($root) | Out-Null
}
$rootEl = $doc.DocumentElement
if ($rootEl.Name -ne "configuration") {
    $newRoot = $doc.CreateElement("configuration")
    $doc.RemoveChild($rootEl) | Out-Null
    $doc.AppendChild($newRoot) | Out-Null
    $rootEl = $newRoot
}

function Get-Or-Create($parent, $name) {
    $n = $parent.SelectSingleNode($name)
    if ($n -eq $null) {
        $n = $parent.OwnerDocument.CreateElement($name)
        $parent.AppendChild($n) | Out-Null
    }
    return $n
}

$startup = Get-Or-Create $rootEl "startup"
if ($startup.SelectSingleNode("supportedRuntime") -eq $null) {
    $sr = $doc.CreateElement("supportedRuntime")
    $sr.SetAttribute("version", "v4.0")
    $sr.SetAttribute("sku", ".NETFramework,Version=v4.8")
    $startup.AppendChild($sr) | Out-Null
}

$runtime = Get-Or-Create $rootEl "runtime"

$sw = $runtime.SelectSingleNode("AppContextSwitchOverrides")
if ($sw -eq $null) {
    $sw = $doc.CreateElement("AppContextSwitchOverrides")
    $runtime.AppendChild($sw) | Out-Null
    $existingVal = ""
} else {
    $existingVal = [string]$sw.GetAttribute("value")
}
$need = @("Switch.System.IO.UseLegacyPathHandling=false", "Switch.System.IO.BlockLongPaths=false")
$parts = @()
if ($existingVal) { $parts = $existingVal.Split(';') | Where-Object { $_ -ne "" } }
foreach ($n in $need) { if ($parts -notcontains $n) { $parts += $n } }
$sw.SetAttribute("value", ($parts -join ";"))

$adm = Get-Or-Create $runtime "appDomainManagerAssembly"
$adm.SetAttribute("value", "PCLUnlock, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null")
$admt = Get-Or-Create $runtime "appDomainManagerType"
$admt.SetAttribute("value", "PCLUnlock.PluginDomainManager")

$ws = New-Object System.Xml.XmlWriterSettings
$ws.Indent = $true
$ws.Encoding = New-Object System.Text.UTF8Encoding($false)
$wr = [System.Xml.XmlWriter]::Create($cfgPath, $ws)
try { $doc.Save($wr) } finally { $wr.Close() }

Write-Step ("已写入配置：" + $cfgPath)
Write-Host ""
Write-Host "[OK] 安装完成。现在直接启动 PCL2 即可，下载页不再被“关闭下载”拦截。" -ForegroundColor Green
Write-Host "     安装日志会写入 PCL\pclunlock.log（显示 ok: HasDeveloperKey -> true 表示插件生效）。"
Write-Host "     卸载：运行 Uninstall.bat，或删除 PCLUnlock.dll 与上面这个 .exe.config。"