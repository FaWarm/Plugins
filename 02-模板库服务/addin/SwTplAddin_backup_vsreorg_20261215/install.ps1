param(
  [string]$DllPath = (Join-Path $PSScriptRoot "bin\SwTplAddin.dll"),
  [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "SwTplAddin")
)

$ErrorActionPreference = "Stop"

# mscoree cannot resolve a CodeBase path containing non-ASCII characters,
# so the add-in is installed to an ASCII directory under LOCALAPPDATA.
if ($InstallDir -match '[^\x20-\x7E]') {
  throw "InstallDir must be an ASCII path: $InstallDir"
}

$addinGuid = "{7F3E2A7C-59B4-4E4B-9C1D-6C2A0B5D9E31}"
$paneGuid  = "{B3C9F1D2-8A44-4F6B-A1E0-2D7C5E9B4A63}"

$bin = Split-Path -Parent (Resolve-Path $DllPath).Path
$sourceDll = (Resolve-Path $DllPath).Path
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
$locked = @()
foreach ($file in Get-ChildItem (Join-Path $bin "*.dll")) {
  try { Copy-Item $file.FullName $InstallDir -Force }
  catch { $locked += $file.Name }
}
# 图标资源：按钮 PNG + 插件 BMP/ICO，TaskPane 和菜单都引用安装目录下的 icons。
$srcIcons = Join-Path $bin "icons"
if (Test-Path $srcIcons) {
  $dstIcons = Join-Path $InstallDir "icons"
  New-Item -ItemType Directory -Force -Path $dstIcons | Out-Null
  Copy-Item -Path (Join-Path $srcIcons "*") -Destination $dstIcons -Force
}
$defaultDll = Join-Path $InstallDir "SwTplAddin.dll"
if (-not (Test-Path $defaultDll)) {
  throw "SwTplAddin.dll was not copied to $InstallDir. Close SolidWorks and retry."
}
if ($locked.Count -gt 0) {
  Write-Host "WARN: locked by a running SolidWorks, close it to pick up new binaries: $($locked -join ', ')"
}
foreach ($name in @("direct.json")) {
  $source = Join-Path $bin $name
  if (Test-Path $source) { Copy-Item -Path $source -Destination $InstallDir -Force }
}
foreach ($name in @("gateway.json", "start_gateway.bat")) {
  $stale = Join-Path $InstallDir $name
  if (Test-Path $stale) {
    Remove-Item -Path $stale -Force -ErrorAction SilentlyContinue
    Write-Host "Removed stale Python-gateway file: $name"
  }
}

# Prefer the standard assembly name. SolidWorks only creates a stable add-in entry
# when Class/Assembly/CodeBase all agree; a versioned copy is a fallback for a locked DLL.
$dll = $defaultDll
try {
  Copy-Item -Path $sourceDll -Destination $defaultDll -Force -ErrorAction Stop
} catch {
  $dll = Join-Path $InstallDir "SwTplAddin.direct.dll"
  Copy-Item -Path $sourceDll -Destination $dll -Force
  Write-Host "WARN: default DLL is locked; using versioned copy $(Split-Path -Leaf $dll). Close SolidWorks and rerun install.ps1 to normalize."
}
$versioned = Join-Path $InstallDir "SwTplAddin.direct.dll"
if ($dll -eq $defaultDll -and (Test-Path $versioned)) {
  Remove-Item -Path $versioned -Force -ErrorAction SilentlyContinue
  Write-Host "Removed stale versioned assembly: SwTplAddin.direct.dll"
}
$codeBase = ([uri]$dll).AbsoluteUri
$assembly = "SwTplAddin, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"

function Set-Default($path, $value) {
  if (-not (Test-Path $path)) { New-Item -Path $path -Force | Out-Null }
  Set-Item -Path $path -Value $value
}

function Set-Str($path, $name, $value) {
  New-ItemProperty -Path $path -Name $name -Value $value -PropertyType String -Force | Out-Null
}

$addins = "HKCU:\Software\SolidWorks\Addins\$addinGuid"
New-Item -Path $addins -Force | Out-Null
# SolidWorks loads the add-in only when this default value is 1.
Set-Item -Path $addins -Value 1
Set-Str $addins "Title" "Part Template Library"
Set-Str $addins "Description" "SW part template library TaskPane (C# direct): browse, open copy, parameters, M3 drawing sync."
# Add-in Manager 在 HKLM 读取图标；HKCU 也写一份，保持两处一致。
Set-Str $addins "Icon Path" "icons\plugin_16.png"

$startup = "HKCU:\Software\SolidWorks\AddInsStartup\$addinGuid"
New-Item -Path $startup -Force | Out-Null
Set-Item -Path $startup -Value 1

foreach ($entry in @(
  @{ guid = $addinGuid; progId = "SwTplAddin.SwTplConnect"; cls = "SwTplAddin.SwTplConnect" },
  @{ guid = $paneGuid;  progId = "SwTplAddin.SwTplPane";    cls = "SwTplAddin.SwTplPane" }
)) {
  $cls = "HKCU:\Software\Classes\CLSID\$($entry.guid)"
  $inproc = "$cls\InprocServer32"
  New-Item -Path $inproc -Force | Out-Null
  Set-Item -Path $inproc -Value "mscoree.dll"
  Set-Str $inproc "ThreadingModel" "Both"
  Set-Str $inproc "Class" $entry.cls
  Set-Str $inproc "Assembly" $assembly
  Set-Str $inproc "RuntimeVersion" "v4.0.30319"
  Set-Str $inproc "CodeBase" $codeBase
  Set-Default "$cls\ProgID" $entry.progId

  $prog = "HKCU:\Software\Classes\$($entry.progId)"
  Set-Default $prog $entry.guid
  Set-Default "$prog\CLSID" $entry.guid
}

Write-Host "Installed: $dll"
Write-Host "  Addin : $addinGuid"
Write-Host "  Pane  : $paneGuid"

$hklmAddin = "HKLM:\SOFTWARE\SolidWorks\AddIns\$addinGuid"
if (-not (Test-Path $hklmAddin)) {
  Write-Warning "Add-in is not registered in HKLM; SolidWorks Tools > Add-ins will not list it."
  Write-Warning "Run install-admin.ps1 as Administrator to complete HKLM registration."
} else {
  Write-Host "HKLM add-in registration: present"
}
Write-Host "Restart SolidWorks, then check Tools > Add-ins and the Part menu for the template library entry."
Write-Host "Direct C# mode is active: no Python gateway is required."
