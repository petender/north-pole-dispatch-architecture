$ErrorActionPreference = 'Stop'
$token = azd env get-value ADMIN_TOKEN 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($token)) {
    $bytes = [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
    $token = [Convert]::ToBase64String($bytes)
    azd env set ADMIN_TOKEN $token
    if ($LASTEXITCODE -ne 0) { throw 'Could not save the presenter token in the local azd environment.' }
}
Write-Output 'Presenter token configured. Retrieve locally with: azd env get-value ADMIN_TOKEN'
