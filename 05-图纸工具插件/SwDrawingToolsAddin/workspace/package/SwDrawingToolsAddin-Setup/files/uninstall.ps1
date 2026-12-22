param(
  [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "SwDrawingToolsAddin"),
  [switch]$RemoveFiles,
  [switch]$RemoveFonts,
  [switch]$RestoreFontMap,
  [switch]$DryRun
)

$ErrorActionPreference = "Stop"

# Diagnostic transcript: survives a console window that flashes closed.
try {
  $logPath = Join-Path $env:TEMP "SwDrawingToolsAddin-uninstall-ps.log"
  Start-Transcript -Path $logPath -Force | Out-Null
  Write-Host "Log: $logPath"
} catch { Write-Warning "Transcript disabled: $($_.Exception.Message)" }

$addinGuid = "{8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37}"
$paneGuid  = "{E5C1A8F4-6D20-4B73-9A05-1C8F2E4D7B69}"

$keys = @(
  "Software\SolidWorks\Addins\$addinGuid",
  "Software\SolidWorks\AddInsStartup\$addinGuid",
  "Software\Classes\CLSID\$addinGuid",
  "Software\Classes\CLSID\$paneGuid",
  "Software\Classes\SwDrawingToolsAddin.Connect",
  "Software\Classes\SwDrawingToolsAddin.Pane"
)

$uninstallReg = Join-Path $PSScriptRoot "uninstall-hklm.reg"

function Write-HklmUninstallRegFile($path) {
  $lines = New-Object "System.Collections.Generic.List[string]"
  $lines.Add("Windows Registry Editor Version 5.00")
  $lines.Add("")
  foreach ($k in $keys) {
    $lines.Add("[-HKEY_LOCAL_MACHINE\$k]")
    $lines.Add("")
  }
  [System.IO.File]::WriteAllLines($path, $lines, (New-Object System.Text.UTF8Encoding($false)))
}

Write-Host "[1/5] Remove SolidWorks add-in registration (HKCU + HKLM)"
foreach ($hive in @("HKCU:", "HKLM:")) {
  foreach ($k in $keys) {
    $p = "$hive\$k"
    if (-not (Test-Path $p)) { continue }
    if ($DryRun) { Write-Host "  [DRYRUN] Remove $p"; continue }
    try {
      Remove-Item -LiteralPath $p -Recurse -Force
      Write-Host "  REMOVED $p"
    } catch {
      if ($hive -eq "HKLM:") {
        Write-Warning "  HKLM removal denied: $($_.Exception.Message)"
        try { Write-HklmUninstallRegFile $uninstallReg } catch {}
        Write-Warning "  ACTION: right-click '$uninstallReg' -> Merge, approve as administrator, then restart SolidWorks."
      } else {
        throw "HKCU removal failed: $($_.Exception.Message)"
      }
    }
  }
}
$remaining = @()
foreach ($k in $keys) { if (Test-Path "HKLM:\$k") { $remaining += $k } }
if ($remaining.Count -gt 0 -and -not $DryRun) {
  try {
    Write-HklmUninstallRegFile $uninstallReg
    Write-Host "  HKLM fallback registry file updated: $uninstallReg"
  } catch {}
}

Write-Host "[2/5] User-scope fonts"
if (-not $RemoveFonts) {
  Write-Host "  Kept by default (fonts may be used by existing drawings). Use -RemoveFonts to remove fonts installed by this package."
} else {
  $manifest = Join-Path $InstallDir "fonts\font-manifest.json"
  if (-not (Test-Path $manifest)) {
    Write-Warning "  No font manifest at $manifest; font removal skipped."
  } else {
    $fonts = (Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json).fonts
    $userFontDir = Join-Path $env:LOCALAPPDATA "Microsoft\Windows\Fonts"
    $regPath = "HKCU:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts"
    foreach ($f in $fonts) {
      $regValue = $null
      try { $regValue = (Get-ItemProperty -LiteralPath $regPath -Name $f.reg_name -ErrorAction SilentlyContinue).($f.reg_name) } catch {}
      $installedFont = Join-Path $userFontDir $f.file
      if ($regValue -and ([string]$regValue).Trim() -eq $installedFont -and (Test-Path -LiteralPath $installedFont)) {
        if ($DryRun) {
          Write-Host "  [DRYRUN] Remove font $($f.display)"
        } else {
          Remove-ItemProperty -LiteralPath $regPath -Name $f.reg_name -Force
          Remove-Item -LiteralPath $installedFont -Force
          Write-Host "  REMOVED font $($f.display)"
        }
      } else {
        Write-Host "  SKIP $($f.display): not a user-scope font installed by this package."
      }
    }
  }
}

Write-Host "[3/5] SolidWorks drawfontmap.txt"
$fontMapBackup = Join-Path $InstallDir "workspace\backup\drawfontmap.original.txt"
if ($RestoreFontMap) {
  $fontMapTarget = Join-Path ${env:ProgramFiles} "SOLIDWORKS Corp\SOLIDWORKS\data\drawfontmap.txt"
  if (-not (Test-Path -LiteralPath $fontMapBackup)) {
    Write-Warning "  No backup found: $fontMapBackup"
  } elseif (-not (Test-Path -LiteralPath $fontMapTarget)) {
    Write-Warning "  Target not found: $fontMapTarget"
  } elseif ($DryRun) {
    Write-Host "  [DRYRUN] Restore $fontMapTarget from $fontMapBackup"
  } else {
    try {
      Copy-Item -LiteralPath $fontMapBackup -Destination $fontMapTarget -Force
      Write-Host "  RESTORED $fontMapTarget"
    } catch {
      Write-Warning "  Restore failed (administrator required?): $($_.Exception.Message)"
    }
  }
} else {
  Write-Host "  Kept by default. Original backup: $fontMapBackup"
  Write-Host "  Use -RestoreFontMap (as administrator) to restore the original file."
}

Write-Host "[4/5] Installed files"
if (-not $RemoveFiles) {
  Write-Host "  Kept: $InstallDir"
  Write-Host "  User styles, mappings and logs are preserved. Use -RemoveFiles to send the whole directory to the Recycle Bin."
} elseif (-not (Test-Path -LiteralPath $InstallDir)) {
  Write-Host "  Not installed: $InstallDir"
} elseif ($DryRun) {
  Write-Host "  [DRYRUN] Send to Recycle Bin: $InstallDir"
} else {
  $moved = $false
  try {
    Add-Type -AssemblyName Microsoft.VisualBasic
    [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory(
      $InstallDir,
      [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs,
      [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin)
    $moved = $true
    Write-Host "  SENT TO RECYCLE BIN: $InstallDir"
  } catch {
    Write-Warning "  Recycle Bin failed: $($_.Exception.Message)"
  }
  if (-not $moved) {
    $renamed = "$InstallDir.uninstalled-" + (Get-Date -Format "yyyyMMdd-HHmmss")
    try {
      Rename-Item -LiteralPath $InstallDir -NewName (Split-Path $renamed -Leaf)
      Write-Host "  RENAMED to $renamed (delete manually after verification)"
    } catch {
      Write-Warning "  Could not rename $InstallDir : $($_.Exception.Message)"
    }
  }
}

Write-Host "[5/5] Verify"
foreach ($k in @(
  "HKCU:\Software\SolidWorks\Addins\$addinGuid",
  "HKCU:\Software\SolidWorks\AddInsStartup\$addinGuid",
  "HKLM:\SOFTWARE\SolidWorks\Addins\$addinGuid",
  "HKLM:\SOFTWARE\SolidWorks\AddInsStartup\$addinGuid",
  "HKCU:\Software\Classes\CLSID\$addinGuid\InprocServer32",
  "HKLM:\SOFTWARE\Classes\CLSID\$addinGuid\InprocServer32"
)) {
  Write-Host ("  {0} : {1}" -f $k, $(if (Test-Path $k) { "PRESENT" } else { "REMOVED" }))
}
Write-Host ("  HKLM fallback registry file: {0}" -f $uninstallReg)
Write-Host ""
Write-Host "Done. Restart SolidWorks. The add-in should no longer be listed under Tools > Add-ins."
