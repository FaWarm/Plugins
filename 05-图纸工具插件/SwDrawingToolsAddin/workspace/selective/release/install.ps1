param(
  [string]$DllPath = (Join-Path $PSScriptRoot "bin\SwDrawingToolsAddin.dll"),
  [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "SwDrawingToolsAddin")
)

$ErrorActionPreference = "Stop"
if ($InstallDir -match '[^\x20-\x7E]') { throw "InstallDir must be ASCII: $InstallDir" }

$addinGuid = "{8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37}"
$paneGuid  = "{E5C1A8F4-6D20-4B73-9A05-1C8F2E4D7B69}"

$bin = Split-Path -Parent (Resolve-Path $DllPath).Path
$sourceDll = (Resolve-Path $DllPath).Path
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null

$locked = @()
foreach ($file in Get-ChildItem (Join-Path $bin "*.dll")) {
  try { Copy-Item $file.FullName $InstallDir -Force }
  catch { $locked += $file.Name }
}

$srcTools = Join-Path $bin "tools"
if (Test-Path $srcTools) {
  $dstTools = Join-Path $InstallDir "tools"
  New-Item -ItemType Directory -Force -Path $dstTools | Out-Null
  Copy-Item -Path (Join-Path $srcTools "*") -Destination $dstTools -Force
}

$srcIcons = Join-Path $bin "icons"
if (Test-Path $srcIcons) {
  $dstIcons = Join-Path $InstallDir "icons"
  New-Item -ItemType Directory -Force -Path $dstIcons | Out-Null
  Copy-Item -Path (Join-Path $srcIcons "*") -Destination $dstIcons -Force
}

$srcConfig = Join-Path $bin "config"
if (Test-Path $srcConfig) {
  $dstConfig = Join-Path $InstallDir "config"
  New-Item -ItemType Directory -Force -Path $dstConfig | Out-Null
  # Preserve the active profile edited from the plugin UI. Reinstalls only refresh
  # the shipped GB default and the other read-only configuration documents.
  foreach ($file in Get-ChildItem -Path $srcConfig -File) {
    $target = Join-Path $dstConfig $file.Name
    if ($file.Name -eq "dwg-style-profile.json" -and (Test-Path $target)) {
      Write-Host "Kept user-edited profile: $target"
      continue
    }
    Copy-Item -Path $file.FullName -Destination $target -Force
  }
}

$dll = Join-Path $InstallDir "SwDrawingToolsAddin.dll"
try { Copy-Item -Path $sourceDll -Destination $dll -Force -ErrorAction Stop }
catch { throw "Cannot copy DLL to $dll. Close SolidWorks and retry. $($_.Exception.Message)" }
if ($locked.Count -gt 0) {
  Write-Warning "Some DLLs are locked by running SolidWorks: $($locked -join ', ')"
}

$codeBase = ([uri]$dll).AbsoluteUri
# Keep AssemblyVersion at 1.0.0.0: it is the COM registration identity already in HKLM.
$assembly = "SwDrawingToolsAddin, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"

function Set-Default($path, $value) {
  if (-not (Test-Path $path)) { New-Item -Path $path -Force | Out-Null }
  Set-Item -Path $path -Value $value
}
function Set-Str($path, $name, $value) {
  New-ItemProperty -Path $path -Name $name -Value $value -PropertyType String -Force | Out-Null
}
function Write-HklmRegFile($path) {
  $lines = New-Object "System.Collections.Generic.List[string]"
  $lines.Add("Windows Registry Editor Version 5.00")
  $lines.Add("")
  foreach ($entry in @(
    @{ guid = $addinGuid; progId = "SwDrawingToolsAddin.Connect"; cls = "SwDrawingToolsAddin.SwDrawingToolsConnect" },
    @{ guid = $paneGuid;  progId = "SwDrawingToolsAddin.Pane";    cls = "SwDrawingToolsAddin.SwDrawingToolsPane" }
  )) {
    $hklmCls = "HKEY_LOCAL_MACHINE\SOFTWARE\Classes\CLSID\$($entry.guid)"
    $lines.Add("[$hklmCls]")
    $lines.Add("@=`"$($entry.cls)`"")
    $lines.Add("")
    $lines.Add("[$hklmCls\InprocServer32]")
    $lines.Add("@=`"mscoree.dll`"")
    $lines.Add("`"ThreadingModel`"=`"Both`"")
    $lines.Add("`"Class`"=`"$($entry.cls)`"")
    $lines.Add("`"Assembly`"=`"$assembly`"")
    $lines.Add("`"RuntimeVersion`"=`"v4.0.30319`"")
    $lines.Add("`"CodeBase`"=`"$codeBase`"")
    $lines.Add("")
    $lines.Add("[$hklmCls\ProgID]")
    $lines.Add("@=`"$($entry.progId)`"")
    $lines.Add("")
    $lines.Add("[HKEY_LOCAL_MACHINE\SOFTWARE\Classes\$($entry.progId)]")
    $lines.Add("@=`"$($entry.progId)`"")
    $lines.Add("")
    $lines.Add("[HKEY_LOCAL_MACHINE\SOFTWARE\Classes\$($entry.progId)\CLSID]")
    $lines.Add("@=`"$($entry.guid)`"")
    $lines.Add("")
  }
  $lines.Add("[HKEY_LOCAL_MACHINE\SOFTWARE\SolidWorks\Addins\$addinGuid]")
  $lines.Add("@=dword:00000001")
  $lines.Add("`"Title`"=`"Drawing Tools`"")
  $lines.Add("`"Description`"=`"Drawing dimension layout optimizer and DWG mapping export.`"")
  $lines.Add("`"Icon Path`"=`"icons\\plugin_16.png`"")
  $lines.Add("")
  $lines.Add("[HKEY_LOCAL_MACHINE\SOFTWARE\SolidWorks\AddInsStartup\$addinGuid]")
  $lines.Add("@=dword:00000001")
  $lines.Add("")
  [System.IO.File]::WriteAllLines($path, $lines, [System.Text.Encoding]::ASCII)
}

$addins = "HKCU:\Software\SolidWorks\Addins\$addinGuid"
New-Item -Path $addins -Force | Out-Null
Set-Item -Path $addins -Value 1
Set-Str $addins "Title" "Drawing Tools"
Set-Str $addins "Description" "Drawing dimension layout optimizer and DWG mapping export."
Set-Str $addins "Icon Path" "icons\plugin_16.png"

$startup = "HKCU:\Software\SolidWorks\AddInsStartup\$addinGuid"
New-Item -Path $startup -Force | Out-Null
Set-Item -Path $startup -Value 1

foreach ($hive in @("HKCU", "HKLM")) {
  $classes = "$hive`:\Software\Classes"
  try {
    foreach ($entry in @(
      @{ guid = $addinGuid; progId = "SwDrawingToolsAddin.Connect"; cls = "SwDrawingToolsAddin.SwDrawingToolsConnect" },
      @{ guid = $paneGuid;  progId = "SwDrawingToolsAddin.Pane";    cls = "SwDrawingToolsAddin.SwDrawingToolsPane" }
    )) {
      $cls = Join-Path $classes "CLSID\$($entry.guid)"
      $inproc = Join-Path $cls "InprocServer32"
      New-Item -Path $inproc -Force | Out-Null
      Set-Item -Path $inproc -Value "mscoree.dll"
      Set-Str $inproc "ThreadingModel" "Both"
      Set-Str $inproc "Class" $entry.cls
      Set-Str $inproc "Assembly" $assembly
      Set-Str $inproc "RuntimeVersion" "v4.0.30319"
      Set-Str $inproc "CodeBase" $codeBase
      Set-Default (Join-Path $cls "ProgID") $entry.progId

      $prog = Join-Path $classes $entry.progId
      Set-Default $prog $(if ($hive -eq "HKLM") { $entry.progId } else { $entry.guid })
      Set-Default (Join-Path $prog "CLSID") $entry.guid
    }
    Write-Host "COM registration written to $hive."
  } catch {
    if ($hive -eq "HKLM") {
      $regPath = Join-Path $PSScriptRoot "install-hklm.reg"
      Write-HklmRegFile $regPath
      Write-Warning "HKLM COM registration skipped: $($_.Exception.Message)"
      Write-Warning "Approve $regPath with administrator rights to enable automatic Add-in loading."
    } else {
      throw
    }
  }
}

# Merge reference font map into SolidWorks drawfontmap.txt (idempotent).
try {
  $fontDir = Join-Path $env:LOCALAPPDATA "SwDrawingToolsAddin\workspace\fonts"
  $fragment = Get-ChildItem -LiteralPath $fontDir -Filter "drawfontmap.fragment-*.txt" -ErrorAction SilentlyContinue |
              Sort-Object Name -Descending | Select-Object -First 1
  if ($fragment) {
    $asm = [System.Reflection.Assembly]::LoadFrom($dll)
    $type = $asm.GetType("SwDrawingToolsAddin.FontMapInstaller")
    if ($type) {
      $target = $type.GetProperty("DefaultFontMapPath").GetValue($null, $null)
      $method = $type.GetMethod("Apply", [Type[]]@([string], [string]))
      $result = $method.Invoke($null, @($fragment.FullName, $target))
      Write-Host "Font map: $result"
    }
  } else {
    Write-Warning "No font map fragment found under $fontDir"
  }
} catch {
  Write-Warning "Font map merge failed: $($_.Exception.Message)"
}

Write-Host "Installed: $dll"
Write-Host "  Addin: $addinGuid"
Write-Host "  Pane : $paneGuid"
Write-Host "Restart SolidWorks, open a drawing, then use Tools > Drawing Tools."
