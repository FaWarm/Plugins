$ErrorActionPreference = "Stop"

$sw = $null
try {
  $sw = [Runtime.InteropServices.Marshal]::GetActiveObject("SldWorks.Application")
  Write-Host "attached to running SolidWorks"
} catch {
  Write-Host "SKIP: SolidWorks is not running"
  exit 3
}

$type = [Type]::GetTypeFromProgID("SwTplAddin.SwTplConnect")
if ($null -eq $type) {
  Write-Host "FAIL: add-in ProgID not registered; run install.ps1"
  exit 2
}

$connect = [Activator]::CreateInstance($type)
try {
  $ok = $connect.ConnectToSW($sw, 4242)
  Write-Host "ConnectToSW: $ok"
  Start-Sleep -Seconds 10

  Add-Type -AssemblyName System.Windows.Forms, System.Drawing
  Add-Type -Namespace Win32 -Name Foreground -MemberDefinition @"
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool SetForegroundWindow(System.IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool ShowWindow(System.IntPtr hWnd, int nCmdShow);
"@
  $swProcess = Get-Process SLDWORKS -ErrorAction SilentlyContinue |
    Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
  if ($swProcess) {
    [Win32.Foreground]::ShowWindow($swProcess.MainWindowHandle, 9) | Out-Null
    [Win32.Foreground]::SetForegroundWindow($swProcess.MainWindowHandle) | Out-Null
    Write-Host "foreground: SLDWORKS pid $($swProcess.Id)"
  } else {
    Write-Host "foreground: SLDWORKS window not found"
  }
  Start-Sleep -Seconds 4

  $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
  $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
  $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
  $path = Join-Path $PSScriptRoot "bin\sw_taskpane.png"
  $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $graphics.Dispose()
  $bitmap.Dispose()
  Write-Host "screenshot: $path"
} finally {
  try {
    $off = $connect.DisconnectFromSW()
    Write-Host "DisconnectFromSW: $off"
  } catch {
    Write-Host "DisconnectFromSW failed: $($_.Exception.Message)"
  }
}
