$ErrorActionPreference = "Stop"

$addinGuid = "{7F3E2A7C-59B4-4E4B-9C1D-6C2A0B5D9E31}"
$paneGuid  = "{B3C9F1D2-8A44-4F6B-A1E0-2D7C5E9B4A63}"

foreach ($path in @(
  "HKCU:\Software\SolidWorks\Addins\$addinGuid",
  "HKCU:\Software\SolidWorks\AddInsStartup\$addinGuid",
  "HKCU:\Software\Classes\CLSID\$addinGuid",
  "HKCU:\Software\Classes\CLSID\$paneGuid",
  "HKCU:\Software\Classes\SwTplAddin.SwTplConnect",
  "HKCU:\Software\Classes\SwTplAddin.SwTplPane"
)) {
  if (Test-Path $path) {
    Remove-Item -Path $path -Recurse -Force
    Write-Host "Removed $path"
  }
}

Write-Host "Add-in unregistered. Restart SolidWorks to unload it."
