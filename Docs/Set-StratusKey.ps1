# [16-12-2026] Saves the Zoho Stratus key in .NET User Secrets; nothing is shown on screen or written to the project.
# Zoho's "Generate Code" is valid only for minutes. This swaps it for the lasting key (refresh token) the API needs.
# Run again on a new PC or for another Zoho account:  powershell -ExecutionPolicy Bypass -File Docs\Set-StratusKey.ps1
param(
    [string]$BucketUrl   = 'https://tns-bucket-development.zohostratus.in',
    [string]$AccountsUrl = 'https://accounts.zoho.in',
    [string]$Project
)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$OutputEncoding = New-Object Text.ASCIIEncoding
if (-not $Project) { $Project = Join-Path $PSScriptRoot '..\TNServicesApp_API\TNServicesApp_API.csproj' }

# Only what the API needs: upload, download, delete and read the bucket
$scope = 'Stratus.fileop.CREATE,Stratus.fileop.READ,ZohoCatalyst.buckets.READ,ZohoCatalyst.buckets.objects.READ,ZohoCatalyst.buckets.objects.DELETE'

# Typed or pasted text stays hidden. Zoho's values are long, so a short one was not pasted fully.
function Read-Hidden([string]$label) {
    while ($true) {
        $secure = Read-Host $label -AsSecureString
        $text = (New-Object Net.NetworkCredential('', $secure)).Password.Trim()
        if ($text.Length -ge 20) { return $text }
        Write-Host '  That was too short. Copy it again, then RIGHT-CLICK here to paste.' -ForegroundColor Yellow
    }
}

Write-Host "`nPaste with a RIGHT-CLICK, then press Enter. You will see only stars.`n" -ForegroundColor Cyan
$clientId     = Read-Hidden 'Step 1 of 3 - Client ID'
$clientSecret = Read-Hidden 'Step 2 of 3 - Client Secret'

Set-Clipboard $scope   # also removes the secret from the clipboard
Write-Host "`nThe SCOPE is now copied for you. On the Zoho page, tab 'Generate Code':" -ForegroundColor Cyan
Write-Host "  1. Empty the Scope box and paste there (Ctrl+V).`n  2. Choose 10 minutes and click Create.`n  3. Copy the code Zoho shows and come back here.`n"
$code = Read-Hidden 'Step 3 of 3 - Code'
Set-Clipboard ' '

# 1. Code -> lasting key. Zoho answers 200 with an "error" field when something is wrong.
$token = Invoke-RestMethod "$AccountsUrl/oauth/v2/token" -Method Post -Body @{
    grant_type = 'authorization_code'; client_id = $clientId; client_secret = $clientSecret; code = $code
}
if (-not $token.refresh_token) {
    $hint = switch ($token.error) {
        'invalid_code'          { 'The code is expired or already used. Generate a new one and run this again.' }
        'invalid_client'        { 'Wrong Client ID, or it belongs to another data centre (it must be api-console.zoho.in).' }
        'invalid_client_secret' { 'Wrong Client Secret.' }
        default                 { 'Generate a new code and run this again.' }
    }
    Write-Host "NOT SAVED ($($token.error)). $hint" -ForegroundColor Red
    exit 1
}

# 2. Save through standard input, so the key never appears in a command line
@{ 'Stratus:ClientId' = $clientId; 'Stratus:ClientSecret' = $clientSecret; 'Stratus:RefreshToken' = $token.refresh_token } |
    ConvertTo-Json -Compress | dotnet user-secrets set --project $Project | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Host 'NOT SAVED. User Secrets refused the key.' -ForegroundColor Red; exit 1 }
Write-Host 'SAVED in User Secrets.' -ForegroundColor Green

# 3. Ask the bucket for a file that does not exist: "no such file" proves the key may read this bucket
try {
    Invoke-WebRequest "$BucketUrl/connection-check" -Headers @{ Authorization = "Zoho-oauthtoken $($token.access_token)" } -UseBasicParsing | Out-Null
    $answer = 'key_not_found'
} catch {
    $answer = "$($_.ErrorDetails.Message) $($_.Exception.Message)"
    # Windows PowerShell keeps the reason text in the answer itself
    if ($_.Exception.Response -is [Net.HttpWebResponse]) {
        $stream = $_.Exception.Response.GetResponseStream(); $stream.Position = 0
        $answer += " " + (New-Object IO.StreamReader $stream).ReadToEnd()
    }
}
if ($answer -match 'key_not_found') { Write-Host "CONNECTED to $BucketUrl" -ForegroundColor Green }
else { Write-Host "Saved, but the bucket check failed: $answer" -ForegroundColor Yellow }
