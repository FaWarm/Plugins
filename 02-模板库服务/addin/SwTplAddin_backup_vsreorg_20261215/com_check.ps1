$ErrorActionPreference = "Continue"
foreach ($progId in @("SwTplAddin.SwTplConnect", "SwTplAddin.SwTplPane")) {
  $type = [Type]::GetTypeFromProgID($progId)
  if ($null -eq $type) {
    Write-Host "FAIL  $progId : ProgID not registered"
    continue
  }
  try {
    $instance = [Activator]::CreateInstance($type)
    Write-Host "PASS  $progId : $($instance.GetType().FullName)"
  } catch {
    Write-Host "FAIL  $progId : $($_.Exception.Message)"
  }
}
