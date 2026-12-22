param(
  [string]$SourceDir = "D:\09-功能测试（临时文件）\SW插件研究\02-模板库服务\addin\SwTplAddin",
  [string]$ServiceRoot = "D:\09-功能测试（临时文件）\SW插件研究\02-模板库服务",
  [string]$LibraryRoot = (Join-Path $ServiceRoot "template_lib")
)

$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$swRedist = "C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS\api\redist"
$swRoot = "C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS"
$sqliteDll = Join-Path $swRoot "System.Data.SQLite.dll"
$srcDir = Join-Path $PSScriptRoot "src"
$outDir = Join-Path $PSScriptRoot "bin"
$exe = Join-Path $outDir "SwDotNetCtrl-Mcp.exe"

if (-not (Test-Path $csc)) { throw "csc.exe not found: $csc" }
if (-not (Test-Path (Join-Path $swRedist "SolidWorks.Interop.sldworks.dll"))) {
  throw "SolidWorks interop not found: $swRedist"
}
if (-not (Test-Path $sqliteDll)) { throw "System.Data.SQLite.dll not found: $sqliteDll" }
if (-not (Test-Path $SourceDir)) { throw "SourceDir not found: $SourceDir" }

New-Item -ItemType Directory -Force -Path $srcDir | Out-Null
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $PSScriptRoot "logs") | Out-Null

# 复用 Add-in 中已实机验证的 .NET 直连层；MCP 只新增协议与工具注册。
foreach ($name in @(
  "DirectConfig.cs", "DirectJson.cs", "DirectDb.cs", "Guard.cs", "SwComHost.cs",
  "SwDirect.cs", "DirectDrawingSync.cs", "TplDirectService.cs"
)) {
  $source = Join-Path $SourceDir $name
  if (-not (Test-Path $source)) { throw "Missing source file: $source" }
  Copy-Item -Path $source -Destination (Join-Path $srcDir $name) -Force
}

$sources = Get-ChildItem -Path $srcDir -Filter "*.cs" | ForEach-Object { $_.FullName } | Sort-Object
if ($sources.Count -lt 8) { throw "C# sources incomplete in $srcDir" }

$refs = @(
  (Join-Path $fw "System.dll"),
  (Join-Path $fw "System.Core.dll"),
  (Join-Path $fw "System.Drawing.dll"),
  (Join-Path $fw "System.Data.dll"),
  (Join-Path $fw "System.Web.Extensions.dll"),
  $sqliteDll,
  (Join-Path $swRedist "SolidWorks.Interop.sldworks.dll"),
  (Join-Path $swRedist "SolidWorks.Interop.swconst.dll"),
  (Join-Path $swRedist "SolidWorks.Interop.swpublished.dll")
) | ForEach-Object { "/r:`"$_`"" }

$argsList = @(
  "/nologo", "/target:exe", "/codepage:65001", "/platform:x64",
  "/out:`"$exe`""
) + $refs + $sources

& $csc $argsList
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

foreach ($name in @(
  "SolidWorks.Interop.sldworks.dll",
  "SolidWorks.Interop.swconst.dll",
  "SolidWorks.Interop.swpublished.dll"
)) {
  Copy-Item -Path (Join-Path $swRedist $name) -Destination $outDir -Force
}
Copy-Item -Path $sqliteDll -Destination $outDir -Force

$direct = [ordered]@{
  service_root = $ServiceRoot
  library_root = $LibraryRoot
}
$direct | ConvertTo-Json | Set-Content -Encoding UTF8 (Join-Path $outDir "direct.json")

Write-Host "Built: $exe"
Write-Host "Sources: $($sources.Count) C# files"
Write-Host "Direct config: $(Join-Path $outDir 'direct.json')"
Write-Host ("Client config: " + (Join-Path $PSScriptRoot "mcp.json"))

