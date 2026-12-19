$ErrorActionPreference = "Stop"

$msbCandidates = @(
  "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
  "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe"
)
$msbuild = $null
foreach ($c in $msbCandidates) { if (Test-Path $c) { $msbuild = $c; break } }
if (-not $msbuild) { throw "MSBuild.exe not found." }

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$swRedist = "C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS\api\redist"
$outDir = Join-Path $PSScriptRoot "bin"
$dll = Join-Path $outDir "SwDrawingToolsAddin.dll"

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

# Remove one-off diagnostic executables left from earlier troubleshooting.
foreach ($legacy in @("AnnoProbe", "EnumDump", "LayerExportProbe", "MapDiag", "MapExportProbe", "PrefProbe", "ViewLayerProbe")) {
  $legacyExe = Join-Path $outDir ($legacy + ".exe")
  if (Test-Path $legacyExe) { Remove-Item -Path $legacyExe -Force }
}

& $msbuild (Join-Path $PSScriptRoot "SwDrawingToolsAddin.csproj") /t:Build /p:Configuration=Debug /p:Platform=x64 /v:minimal /nologo
if ($LASTEXITCODE -ne 0) { throw "MSBuild failed: $LASTEXITCODE" }
if (-not (Test-Path $dll)) { throw "SwDrawingToolsAddin.dll was not produced." }

$refs = @(
  (Join-Path $fw "System.dll"),
  (Join-Path $fw "System.Core.dll"),
  (Join-Path $fw "System.Drawing.dll"),
  (Join-Path $fw "System.Windows.Forms.dll"),
  (Join-Path $fw "System.Web.Extensions.dll"),
  (Join-Path $fw "System.Xaml.dll"),
  "C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\PresentationFramework.dll",
  "C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\PresentationCore.dll",
  "C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\WindowsBase.dll",
  "C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\WindowsFormsIntegration.dll",
  $dll,
  (Join-Path $outDir "ACadSharp.dll"),
  (Join-Path $swRedist "SolidWorks.Interop.sldworks.dll"),
  (Join-Path $swRedist "SolidWorks.Interop.swconst.dll"),
  (Join-Path $swRedist "SolidWorks.Interop.swpublished.dll")
) | ForEach-Object { "/r:$_" }

foreach ($name in @("CoreSmoke", "PaneSmoke", "PaneLive", "LiveSmoke", "AcadSharpSmoke", "FrameDiag", "DimColorDiag", "BlockApiProbe", "CadApiProbe", "BlockStatDiag", "_OpenKeep", "LayoutProbe", "PerViewLayoutProbe", "RegionProbe", "TemplateProbe", "RegionScanProbe", "TextProbe", "CheckProbe", "PageProbe", "PageScopeProbe", "MultiSheetProbe", "BatchProbe", "SwApiProbe", "QuickOpenProbe", "CrossFrame", "TableProbe", "EvidenceProbe", "EntityListDiag", "ViewInfoProbe", "BlockDumpDiag", "RawExportProbe", "DocCtl", "FlowBisect", "ApiProbe", "SvcProbe", "StyleDumpDiag", "PolishSpecDiag", "ReflectDiag")) {
  $exe = Join-Path $outDir ($name + ".exe")
  $args = @("/nologo", "/target:exe", "/codepage:65001", "/platform:x64", "/out:$exe") +
          $refs + (Join-Path $PSScriptRoot ("Tests\" + $name + ".cs"))
  $compilerOut = & $csc $args 2>&1
  if ($LASTEXITCODE -ne 0) { $compilerOut | Select-Object -First 12; throw "$name csc failed: $LASTEXITCODE" }
}

foreach ($name in @("SolidWorks.Interop.sldworks.dll", "SolidWorks.Interop.swconst.dll", "SolidWorks.Interop.swpublished.dll")) {
  Copy-Item -Path (Join-Path $swRedist $name) -Destination $outDir -Force
}

$configOut = Join-Path $outDir "config"
New-Item -ItemType Directory -Force -Path $configOut | Out-Null
Copy-Item -Path (Join-Path $PSScriptRoot "config\*") -Destination $configOut -Force

$toolsOut = Join-Path $outDir "tools"
New-Item -ItemType Directory -Force -Path $toolsOut | Out-Null
Copy-Item -Path (Join-Path $PSScriptRoot "tools\*") -Destination $toolsOut -Force

# Copy icons from the local icons folder; keep this script ASCII-only.
$iconsRoot = "$PSScriptRoot\icons"
if (Test-Path -LiteralPath $iconsRoot) {
  $iconOut = Join-Path $outDir "icons"
  New-Item -ItemType Directory -Force -Path $iconOut | Out-Null
  Copy-Item -Path "$iconsRoot\*" -Destination $iconOut -Force
}

Write-Host "Built: $dll"




