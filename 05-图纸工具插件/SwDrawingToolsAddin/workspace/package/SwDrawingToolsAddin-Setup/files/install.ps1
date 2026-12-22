param(
  [string]$PayloadDir = (Join-Path $PSScriptRoot "payload"),
  [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "SwDrawingToolsAddin"),
  [switch]$NoFonts
)

$ErrorActionPreference = "Stop"

# Diagnostic transcript: survives a console window that flashes closed on the
# target machine. Failure to log must never abort the install.
try {
  $logPath = Join-Path $env:TEMP "SwDrawingToolsAddin-install-ps.log"
  Start-Transcript -Path $logPath -Force | Out-Null
  Write-Host "Log: $logPath"
} catch { Write-Warning "Transcript disabled: $($_.Exception.Message)" }

$addinGuid = "{8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37}"
$paneGuid  = "{E5C1A8F4-6D20-4B73-9A05-1C8F2E4D7B69}"

$payload = (Resolve-Path $PayloadDir).Path
if (-not (Test-Path (Join-Path $payload "SwDrawingToolsAddin.dll"))) {
  throw "Payload DLL not found: $payload"
}

$locked = @()
function Copy-Payload($from, $to) {
  New-Item -ItemType Directory -Force -Path $to | Out-Null
  # 递归复制：字体、配置等多层目录必须整树带入，不能用 -File 只取顶层。
  foreach ($item in Get-ChildItem -LiteralPath $from) {
    $dst = Join-Path $to $item.Name
    try {
      if ($item.PSIsContainer) {
        Copy-Item -LiteralPath $item.FullName -Destination $dst -Recurse -Force
      } else {
        Copy-Item -LiteralPath $item.FullName -Destination $dst -Force
      }
    } catch { $script:locked += $item.Name }
  }
}

Write-Host "[1/5] Install payload to $InstallDir"
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Payload (Join-Path $payload "") $InstallDir
foreach ($sub in @("config", "icons", "fonts")) {
  $src = Join-Path $payload $sub
  if (Test-Path $src) { Copy-Payload $src (Join-Path $InstallDir $sub) }
}
if ($locked.Count -gt 0) {
  Write-Warning "Locked files (close SolidWorks and retry): $($locked -join ', ')"
}

$dll = Join-Path $InstallDir "SwDrawingToolsAddin.dll"
$codeBase = ([uri]$dll).AbsoluteUri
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
  [System.IO.File]::WriteAllLines($path, $lines, (New-Object System.Text.UTF8Encoding($false)))
}

Write-Host "[2/5] Register COM + SolidWorks Add-in (HKCU)"
$addins = "HKCU:\Software\SolidWorks\Addins\$addinGuid"
New-Item -Path $addins -Force | Out-Null
Set-Item -Path $addins -Value 1
Set-Str $addins "Title" "Drawing Tools"
Set-Str $addins "Description" "Drawing dimension layout optimizer and DWG mapping export."
Set-Str $addins "Icon Path" "icons\plugin_16.png"
$startup = "HKCU:\Software\SolidWorks\AddInsStartup\$addinGuid"
New-Item -Path $startup -Force | Out-Null
Set-Item -Path $startup -Value 1

# Register the add-in in HKLM too. Some SolidWorks setups only scan the machine
# hive for "Tools > Add-ins"; writing HKCU alone leaves the add-in invisible.
$hklmAddins = "HKLM:\SOFTWARE\SolidWorks\Addins\$addinGuid"
$hklmStartup = "HKLM:\SOFTWARE\SolidWorks\AddInsStartup\$addinGuid"
try {
  New-Item -Path $hklmAddins -Force | Out-Null
  Set-Item -Path $hklmAddins -Value 1
  Set-Str $hklmAddins "Title" "Drawing Tools"
  Set-Str $hklmAddins "Description" "Drawing dimension layout optimizer and DWG mapping export."
  Set-Str $hklmAddins "Icon Path" "icons\plugin_16.png"
  New-Item -Path $hklmStartup -Force | Out-Null
  Set-Item -Path $hklmStartup -Value 1
  Write-Host "  HKLM SolidWorks Addins/AddInsStartup written (auto-load enabled)"
} catch {
  Write-Warning "HKLM SolidWorks Addins registration skipped: $($_.Exception.Message)"
}

$regFallback = Join-Path $PSScriptRoot "install-hklm.reg"
try { Write-HklmRegFile $regFallback } catch { Write-Warning "Could not update $regFallback : $($_.Exception.Message)" }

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
    Write-Host "  COM registration written to $hive"
  } catch {
    if ($hive -eq "HKLM") {
      try { Write-HklmRegFile $regFallback } catch {}
      Write-Warning "HKLM COM registration skipped: $($_.Exception.Message)"
      Write-Warning "ACTION: right-click '$regFallback' -> Merge, approve as administrator, then restart SolidWorks."
    } else {
      throw "HKCU COM registration failed: $($_.Exception.Message)"
    }
  }
}

Write-Host "[3/5] Install missing fonts (user scope, no admin required)"
if ($NoFonts) {
  Write-Host "  Font install skipped by -NoFonts"
} else {
  $manifest = Join-Path $InstallDir "fonts\font-manifest.json"
  $fontSrc = Join-Path $InstallDir "fonts"
  $userFontDir = Join-Path $env:LOCALAPPDATA "Microsoft\Windows\Fonts"
  $regPath = "HKCU:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts"
  if (-not (Test-Path $manifest)) {
    Write-Warning "  No font manifest at $manifest; skipped."
  } else {
    New-Item -ItemType Directory -Force -Path $userFontDir | Out-Null
    if (-not (Test-Path $regPath)) { New-Item -Path $regPath -Force | Out-Null }
    $fonts = (Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json).fonts
    $added = 0; $present = 0; $linked = 0; $failed = 0
    foreach ($f in $fonts) {
      $regValue = $null
      try { $regValue = (Get-ItemProperty -LiteralPath $regPath -Name $f.reg_name -ErrorAction SilentlyContinue).($f.reg_name) } catch {}
      $userPath = Join-Path $userFontDir $f.file
      $systemPath = Join-Path $env:WINDIR "Fonts\$($f.file)"
      $inUser = Test-Path -LiteralPath $userPath
      $inSystem = Test-Path -LiteralPath $systemPath

      # Font file already on disk (system dir or user dir) => the glyphs are
      # already usable. Never re-copy over a locked file: Windows/FontCache or
      # another process may hold it, and copying would fail with "in use".
      # Only ensure the HKCU registration points at an existing file.
      if ($inUser -or $inSystem) {
        $target = if ($inUser) { $userPath } else { $systemPath }
        if (-not $regValue -or -not (Test-Path -LiteralPath $target)) {
          try {
            New-ItemProperty -LiteralPath $regPath -Name $f.reg_name -Value $target -PropertyType String -Force | Out-Null
            $linked++
            Write-Host "  Linked existing font: $($f.display) -> $target"
          } catch {
            # Font is already usable via the system dir; a missing HKCU alias
            # is cosmetic. Do not count it as a failed font install.
            Write-Host "  Font file present, HKCU alias skipped: $($f.display) ($($_.Exception.Message))"
          }
        }
        $present++; continue
      }

      $src = Join-Path $fontSrc $f.file
      if (-not (Test-Path $src)) {
        Write-Warning "  Missing packaged font: $src"; $failed++; continue
      }
      # File truly missing: copy to user font dir, with fallback name if locked.
      $dst = $userFontDir
      $copied = $false
      foreach ($candidate in @($f.file, "$($f.file).swdfont")) {
        $candidatePath = Join-Path $userFontDir $candidate
        try {
          Copy-Item -LiteralPath $src -Destination $candidatePath -Force -ErrorAction Stop
          $dst = $candidatePath; $copied = $true; break
        } catch {
          if ($candidate -eq $f.file) { continue }  # try fallback name
          Write-Warning "  Failed: $($f.display): $($_.Exception.Message)"; $failed++
        }
      }
      if (-not $copied) { continue }
      try {
        New-ItemProperty -LiteralPath $regPath -Name $f.reg_name -Value $dst -PropertyType String -Force | Out-Null
        Write-Host "  Installed: $($f.display) -> $dst"
        $added++
      } catch {
        Write-Warning "  Failed (register): $($f.display): $($_.Exception.Message)"; $failed++
      }
    }
    Write-Host "  Fonts: present=$present linked=$linked new=$added failed=$failed"
  }
}

Write-Host "[4/5] Merge SolidWorks drawfontmap.txt (idempotent, best-effort)"
try {
  $fragment = Get-ChildItem -LiteralPath (Join-Path $InstallDir "workspace\fonts") -Filter "drawfontmap.fragment-*.txt" -ErrorAction SilentlyContinue |
              Sort-Object Name -Descending | Select-Object -First 1
  if ($fragment) {
    $asm = [System.Reflection.Assembly]::LoadFrom($dll)
    $type = $asm.GetType("SwDrawingToolsAddin.FontMapInstaller")
    if ($type) {
      $target = $type.GetProperty("DefaultFontMapPath").GetValue($null, $null)
      $method = $type.GetMethod("Apply", [Type[]]@([string], [string]))
      Write-Host "  Font map: $($method.Invoke($null, @($fragment.FullName, $target)))"
    }
  } else {
    Write-Host "  No drawfontmap fragment found (generated on first export)."
  }
} catch { Write-Warning "  Font map merge failed: $($_.Exception.Message)" }

Write-Host "[5/5] Verify"
Write-Host "  Installed: $dll"
Write-Host "  Addin GUID: $addinGuid"
foreach ($path in @(
  "HKCU:\Software\SolidWorks\Addins\$addinGuid",
  "HKCU:\Software\SolidWorks\AddInsStartup\$addinGuid",
  "HKLM:\SOFTWARE\SolidWorks\Addins\$addinGuid",
  "HKLM:\SOFTWARE\SolidWorks\AddInsStartup\$addinGuid",
  "HKCU:\Software\Classes\CLSID\$addinGuid\InprocServer32",
  "HKLM:\SOFTWARE\Classes\CLSID\$addinGuid\InprocServer32"
)) {
  Write-Host ("  {0} : {1}" -f $path, $(if (Test-Path $path) { "OK" } else { "MISSING" }))
}
Write-Host ("  HKLM fallback registry file: {0}" -f $regFallback)
Write-Host ""
Write-Host "Done. Restart SolidWorks, open a drawing, then Tools > Drawing Tools."
Write-Host "If the add-in is not listed under Tools > Add-ins, merge '$regFallback' as administrator and restart SolidWorks."
