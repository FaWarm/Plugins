$ErrorActionPreference = "Stop"
$sw = [Runtime.InteropServices.Marshal]::GetActiveObject("SldWorks.Application")
$type = [Type]::GetTypeFromProgID("SwTplAddin.SwTplConnect")
if ($null -eq $type) { throw "SwTplAddin.SwTplConnect not registered" }
$connect = [Activator]::CreateInstance($type)
$ok = $connect.ConnectToSW($sw, 4242)
Write-Host "ConnectToSW: $ok"
Start-Sleep -Seconds 3
$connect.ShowTplPane()
Write-Host "ShowTplPane called"
# Keep the add-in connected; do NOT call DisconnectFromSW here.
