[CmdletBinding()]
param(
    [string]$Version = "2.0.3",
    [string]$UpdateSigningKeyPath,
    [switch]$SkipTests,
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$clientRoot = Join-Path $repoRoot "client"
$artifactRoot = Join-Path $repoRoot "artifacts\client"
$publishRoot = Join-Path $artifactRoot "build"
$bootstrapRoot = Join-Path $artifactRoot "bootstrap"
$assemblyVersion = if ($Version -match '^\d+\.\d+\.\d+$') { "$Version.0" } else { $Version }

function Assert-NativeSuccess([string]$step) {
    if ($LASTEXITCODE -ne 0) { throw "$step failed with exit code $LASTEXITCODE." }
}

if (Test-Path -LiteralPath $artifactRoot) {
    $resolved = (Resolve-Path -LiteralPath $artifactRoot).Path
    if (-not $resolved.StartsWith((Join-Path $repoRoot "artifacts"), [StringComparison]::OrdinalIgnoreCase)) {
        throw "Unsafe artifact path: $resolved"
    }
    Remove-Item -LiteralPath $artifactRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $publishRoot,$bootstrapRoot -Force | Out-Null

if (-not $SkipTests) {
    dotnet test (Join-Path $clientRoot "tests\BelfProctor.UnitTests\BelfProctor.UnitTests.csproj") --configuration Release
    Assert-NativeSuccess "Client unit tests"
}

dotnet publish (Join-Path $clientRoot "BelfProctor.csproj") -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:Version=$Version -p:AssemblyVersion=$assemblyVersion -p:FileVersion=$assemblyVersion `
    -p:DebugType=None -p:DebugSymbols=false -o $publishRoot
Assert-NativeSuccess "BELF Client publish"
dotnet publish (Join-Path $clientRoot "ActivationBootstrap\Belf.ActivationBootstrap.csproj") -c Release -r win-x64 `
    --self-contained true -p:PublishSingleFile=true -p:Version=$Version -p:DebugType=None -p:DebugSymbols=false -o $bootstrapRoot
Assert-NativeSuccess "Activation bootstrap publish"

Copy-Item -LiteralPath (Join-Path $bootstrapRoot "BELF.ActivationBootstrap.exe") -Destination $publishRoot
Copy-Item -LiteralPath (Join-Path $clientRoot "scripts\setup\install-windows-service.ps1") -Destination $publishRoot

$forbidden = Get-ChildItem -LiteralPath $publishRoot -Recurse -File | Where-Object {
    $_.Extension -in ".pdb", ".cs", ".env", ".key" -or $_.Name -match "private|secret"
}
if ($forbidden) { throw "Forbidden files in client artifact: $($forbidden.FullName -join ', ')" }
if (-not (Test-Path -LiteralPath (Join-Path $publishRoot "BELF.Client.exe"))) { throw "BELF.Client.exe was not published." }

# A patch is the entire published client, not a replacement service executable.
# Keep the signing private key outside the repository. CI may pass the PEM as
# BELF_UPDATE_SIGNING_PRIVATE_PEM instead of writing it to disk.
$privatePem = if ($UpdateSigningKeyPath) {
    Get-Content -LiteralPath $UpdateSigningKeyPath -Raw
} else { $env:BELF_UPDATE_SIGNING_PRIVATE_PEM }
if ($privatePem) {
    $rsa = [System.Security.Cryptography.RSA]::Create()
    try {
        $rsa.ImportFromPem($privatePem)
        $publicPem = $rsa.ExportSubjectPublicKeyInfoPem()
        [System.IO.File]::WriteAllText((Join-Path $publishRoot "belf-update-public.pem"), $publicPem)
        $packageRoot = Join-Path $artifactRoot "update-package"
        $packageDir = Join-Path $packageRoot "payload"
        New-Item -ItemType Directory -Path $packageDir -Force | Out-Null
        Copy-Item -Path (Join-Path $publishRoot "*") -Destination $packageDir -Recurse -Force
        $items = @(Get-ChildItem -LiteralPath $packageDir -Recurse -File | Sort-Object FullName | ForEach-Object {
            [ordered]@{
                path = [System.IO.Path]::GetRelativePath($packageDir, $_.FullName).Replace('\', '/')
                sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
                size = $_.Length
            }
        })
        $manifest = [ordered]@{ version = $Version; files = $items } | ConvertTo-Json -Depth 5 -Compress
        $manifestBytes = [System.Text.Encoding]::UTF8.GetBytes($manifest)
        [System.IO.File]::WriteAllBytes((Join-Path $packageDir "manifest.json"), $manifestBytes)
        $signature = $rsa.SignData($manifestBytes, [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pss)
        [System.IO.File]::WriteAllText((Join-Path $packageDir "manifest.sig"), [Convert]::ToBase64String($signature), [System.Text.Encoding]::ASCII)
        $patchPath = Join-Path $artifactRoot "BelfProctor-Client-$Version.zip"
        [System.IO.Compression.ZipFile]::CreateFromDirectory($packageDir, $patchPath)
        Write-Host "Signed BELF Client patch: $patchPath" -ForegroundColor Green
    } finally { $rsa.Dispose() }
} else {
    Write-Warning "No update signing key supplied: no deployable client patch was built."
}

if (-not $SkipInstaller) {
    $nsisCommand = Get-Command makensis.exe -ErrorAction SilentlyContinue
    $nsisPath = if ($nsisCommand) { $nsisCommand.Source } else { $null }
    if (-not $nsisPath) {
        $candidates = @(
            (Join-Path ${env:ProgramFiles(x86)} "NSIS\makensis.exe"),
            (Join-Path $env:ProgramFiles "NSIS\makensis.exe")
        )
        $nsisPath = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    }
    if (-not $nsisPath) { throw "NSIS 3 (makensis.exe) is not installed. Re-run with -SkipInstaller to publish without EXE installer." }
    $installerRoot = Join-Path $artifactRoot "installer"
    New-Item -ItemType Directory -Path $installerRoot -Force | Out-Null
    & $nsisPath "/DAppVersion=$Version" "/DBuildDir=$publishRoot" "/DOutputDir=$installerRoot" (Join-Path $clientRoot "inno-setup\setup.nsi")
    Assert-NativeSuccess "NSIS compilation"
}

Write-Host "BELF Client artifacts: $artifactRoot" -ForegroundColor Green
