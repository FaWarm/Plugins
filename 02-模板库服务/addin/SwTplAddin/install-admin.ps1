param(
  [string]$DllPath = (Join-Path $PSScriptRoot "bin\SwTplAddin.dll"),
  [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "SwTplAddin")
)

$ErrorActionPreference = "Stop"

$principal = New-Object Security.Principal.WindowsPrincipal(
  [Security.Principal.WindowsIdentity]::GetCurrent()
)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
  throw "Run this script as Administrator. The SolidWorks Add-ins dialog reads HKLM only."
}

$addinGuid = "{7F3E2A7C-59B4-4E4B-9C1D-6C2A0B5D9E31}"
$paneGuid  = "{B3C9F1D2-8A44-4F6B-A1E0-2D7C5E9B4A63}"
$assembly  = "SwTplAddin, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"

$bin = Split-Path -Parent (Resolve-Path $DllPath).Path
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null

# Copy what we can. Running SolidWorks may lock some assemblies; the normal
# install.ps1 has already installed the binaries before this elevated step.
foreach ($file in Get-ChildItem (Join-Path $bin "*.dll")) {
  try { Copy-Item $file.FullName $InstallDir -Force }
  catch { Write-Warning "Skipped locked file: $($file.Name)" }
}
$direct = Join-Path $bin "direct.json"
if (Test-Path $direct) { Copy-Item $direct $InstallDir -Force }
$srcIcons = Join-Path $bin "icons"
if (Test-Path $srcIcons) {
  $dstIcons = Join-Path $InstallDir "icons"
  New-Item -ItemType Directory -Force -Path $dstIcons | Out-Null
  Copy-Item -Path (Join-Path $srcIcons "*") -Destination $dstIcons -Force
}

$dll = Join-Path $InstallDir "SwTplAddin.dll"
if (-not (Test-Path $dll)) {
  throw "Cannot find $dll. Run install.ps1 with normal privileges first."
}
$codeBase = ([uri]$dll).AbsoluteUri

function Set-Str($path, $name, $value) {
  New-ItemProperty -Path $path -Name $name -Value $value -PropertyType String -Force | Out-Null
}
function Set-Default($path, $value) {
  if (-not (Test-Path $path)) { New-Item -Path $path -Force | Out-Null }
  Set-Item -Path $path -Value $value
}

# Required for the add-in to appear in Tools > Add-ins.
$hklmAddin = "HKLM:\SOFTWARE\SolidWorks\AddIns\$addinGuid"
New-Item -Path $hklmAddin -Force | Out-Null
Set-Item -Path $hklmAddin -Value 1
Set-Str $hklmAddin "Title" "Part Template Library"
Set-Str $hklmAddin "Description" "SW part template library TaskPane (C# direct): browse, open copy, parameters, M3 drawing sync."
Set-Str $hklmAddin "Icon Path" "icons\plugin_16.png"

# Register COM server in HKLM as well, so the COM registration is not user-hive only.
foreach ($entry in @(
  @{ guid = $addinGuid; progId = "SwTplAddin.SwTplConnect"; cls = "SwTplAddin.SwTplConnect" },
  @{ guid = $paneGuid;  progId = "SwTplAddin.SwTplPane";    cls = "SwTplAddin.SwTplPane" }
)) {
  $cls = "HKLM:\SOFTWARE\Classes\CLSID\$($entry.guid)"
  $inproc = "$cls\InprocServer32"
  New-Item -Path $inproc -Force | Out-Null
  Set-Item -Path $inproc -Value "mscoree.dll"
  Set-Str $inproc "ThreadingModel" "Both"
  Set-Str $inproc "Class" $entry.cls
  Set-Str $inproc "Assembly" $assembly
  Set-Str $inproc "RuntimeVersion" "v4.0.30319"
  Set-Str $inproc "CodeBase" $codeBase
  Set-Default "$cls\ProgID" $entry.progId

  $prog = "HKLM:\SOFTWARE\Classes\$($entry.progId)"
  Set-Default $prog $entry.guid
  Set-Default "$prog\CLSID" $entry.guid
}

# Load at startup is per-user. Keep this consistent for the current user.
$startup = "HKCU:\Software\SolidWorks\AddInsStartup\$addinGuid"
New-Item -Path $startup -Force | Out-Null
Set-Item -Path $startup -Value 1

Write-Host "HKLM add-in registration completed."
Write-Host "  Add-in : $addinGuid"
Write-Host "  CodeBase: $codeBase"
Write-Host "Restart SolidWorks, then Tools > Add-ins should show 'Part Template Library'."
