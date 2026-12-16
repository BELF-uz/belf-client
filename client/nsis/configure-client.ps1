[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

try {
    $state = Get-ItemProperty -LiteralPath "HKLM:\Software\BELF\Client"
    $configPath = Join-Path $state.InstallDir "appsettings.json"
    $previousPath = Join-Path $state.InstallDir "appsettings.previous.json"
    $utf8 = [System.Text.UTF8Encoding]::new($false, $true)

    $configJson = [System.IO.File]::ReadAllText($configPath, $utf8)
    $config = ConvertFrom-Json -InputObject $configJson

    if ($null -eq $config.ProctorSettings) {
        $config | Add-Member -NotePropertyName ProctorSettings -NotePropertyValue ([pscustomobject]@{})
    }

    function Set-ProctorSetting {
        param(
            [Parameter(Mandatory = $true)]
            [string]$Name,
            [Parameter(Mandatory = $true)]
            [AllowEmptyString()]
            [object]$Value
        )

        $property = $config.ProctorSettings.PSObject.Properties[$Name]
        if ($null -ne $property) {
            $property.Value = $Value
        }
        else {
            $config.ProctorSettings | Add-Member -NotePropertyName $Name -NotePropertyValue $Value
        }
    }

    $clientId = $null
    $encryptionKey = $null

    if (Test-Path -LiteralPath $previousPath) {
        try {
            $previousJson = [System.IO.File]::ReadAllText($previousPath, $utf8)
            $previous = ConvertFrom-Json -InputObject $previousJson
            $clientId = $previous.ProctorSettings.ClientId
            $encryptionKey = $previous.ProctorSettings.EncryptionKey
        }
        catch {
            # A damaged previous configuration must not block a clean install.
        }
    }

    if ([string]::IsNullOrWhiteSpace($clientId)) {
        $clientId = [guid]::NewGuid().ToString()
    }

    if ([string]::IsNullOrWhiteSpace($encryptionKey)) {
        $randomBytes = New-Object byte[] 32
        $random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
        try {
            $random.GetBytes($randomBytes)
        }
        finally {
            $random.Dispose()
        }
        $encryptionKey = [Convert]::ToBase64String($randomBytes)
    }

    Set-ProctorSetting -Name "DeploymentMode" -Value $state.DeploymentMode
    Set-ProctorSetting -Name "WebUrl" -Value $state.WebUrl
    Set-ProctorSetting -Name "ApiUrl" -Value $state.ApiUrl
    Set-ProctorSetting -Name "SupabaseUrl" -Value $state.SupabaseUrl
    Set-ProctorSetting -Name "ServerUrl" -Value $state.ApiUrl
    Set-ProctorSetting -Name "ClientId" -Value $clientId
    Set-ProctorSetting -Name "EncryptionKey" -Value $encryptionKey

    $updatedJson = ConvertTo-Json -InputObject $config -Depth 32
    [System.IO.File]::WriteAllText(
        $configPath,
        $updatedJson,
        [System.Text.UTF8Encoding]::new($false)
    )

    Remove-Item -LiteralPath $previousPath -Force -ErrorAction SilentlyContinue
    exit 0
}
catch {
    exit 1
}
