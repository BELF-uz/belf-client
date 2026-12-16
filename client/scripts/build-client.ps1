[CmdletBinding()]
param(
    [string]$Version = "2.0.3",
    [ValidateSet("", "win-x64", "linux-x64", "linux-arm64", "osx-x64", "osx-arm64")]
    [string]$RuntimeIdentifier = "",
    [string]$UpdateSigningKeyPath,
    [string]$WebView2BootstrapperPath,
    [switch]$SkipTests,
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$clientRoot = Join-Path $repoRoot "client"

function Assert-NativeSuccess([string]$step) {
    if ($LASTEXITCODE -ne 0) { throw "$step failed with exit code $LASTEXITCODE." }
}

function Get-HostRid {
    $architecture = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
    $arch = if ($architecture -eq "arm64") { "arm64" } else { "x64" }
    if ($IsWindows) { return "win-x64" }
    if ($IsLinux) { return "linux-$arch" }
    if ($IsMacOS) { return "osx-$arch" }
    throw "Unsupported build host."
}

if ([string]::IsNullOrWhiteSpace($RuntimeIdentifier)) { $RuntimeIdentifier = Get-HostRid }
$hostRid = Get-HostRid
$targetOs = $RuntimeIdentifier.Split("-")[0]
$hostOs = $hostRid.Split("-")[0]
if ($targetOs -ne $hostOs) {
    throw "Native AOT does not cross-compile between operating systems. Build $RuntimeIdentifier on a matching host (current: $hostRid)."
}

$artifactRoot = Join-Path $repoRoot "artifacts\client\$RuntimeIdentifier"
$payloadRoot = Join-Path $artifactRoot "payload"
$installerBuildRoot = Join-Path $artifactRoot "installer-build"
$bootstrapRoot = Join-Path $artifactRoot "bootstrap"
$desktopRoot = Join-Path $artifactRoot "desktop"
$packageRoot = Join-Path $artifactRoot "package"
$assemblyVersion = if ($Version -match '^\d+\.\d+\.\d+$') { "$Version.0" } else { $Version }
$exeSuffix = if ($RuntimeIdentifier.StartsWith("win-")) { ".exe" } else { "" }

if (Test-Path -LiteralPath $artifactRoot) {
    $resolved = (Resolve-Path -LiteralPath $artifactRoot).Path
    $safeRoot = (Join-Path $repoRoot "artifacts\client")
    if (-not $resolved.StartsWith($safeRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Unsafe artifact path: $resolved"
    }
    Remove-Item -LiteralPath $artifactRoot -Recurse -Force
}
$publishRoots = @($payloadRoot,$installerBuildRoot,$bootstrapRoot,$desktopRoot)
New-Item -ItemType Directory -Path $publishRoots -Force | Out-Null

if (-not $SkipTests) {
    dotnet test (Join-Path $clientRoot "tests\BelfProctor.UnitTests\BelfProctor.UnitTests.csproj") --configuration Release -p:RuntimeIdentifier=$RuntimeIdentifier
    Assert-NativeSuccess "Client unit tests"
}

# The configuration installer is intentionally compiled first. It does not
# embed the client; packaging happens only after both AOT binaries exist.
dotnet publish (Join-Path $clientRoot "Installer\Belf.Installer.csproj") -c Release -r $RuntimeIdentifier -p:PublishAot=true -p:Version=$Version -p:DebugType=None -p:DebugSymbols=false -o $installerBuildRoot
Assert-NativeSuccess "BELF installer publish"

dotnet publish (Join-Path $clientRoot "BelfProctor.csproj") -c Release -r $RuntimeIdentifier -p:PublishAot=true -p:Version=$Version -p:AssemblyVersion=$assemblyVersion -p:FileVersion=$assemblyVersion -p:DebugType=None -p:DebugSymbols=false -o $payloadRoot
Assert-NativeSuccess "BELF Client publish"

dotnet publish (Join-Path $clientRoot "Desktop\Belf.Desktop.csproj") -c Release -r $RuntimeIdentifier -p:PublishAot=false -p:PublishSingleFile=true -p:SelfContained=true -p:Version=$Version -p:AssemblyVersion=$assemblyVersion -p:FileVersion=$assemblyVersion -p:DebugType=None -p:DebugSymbols=false -o $desktopRoot
Assert-NativeSuccess "BELF desktop shell publish"
if ($RuntimeIdentifier.StartsWith("osx-")) {
    $desktopBundle = Join-Path $payloadRoot "BELF.Desktop.app"
    $desktopBundleMacOS = Join-Path $desktopBundle "Contents\MacOS"
    New-Item -ItemType Directory -Path $desktopBundleMacOS -Force | Out-Null
    Copy-Item -Path (Join-Path $desktopRoot "*") -Destination $desktopBundleMacOS -Recurse -Force
    $desktopInfo = @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "https://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key><string>en</string>
  <key>CFBundleDisplayName</key><string>BELF</string>
  <key>CFBundleExecutable</key><string>BELF.Desktop</string>
  <key>CFBundleIconFile</key><string>BelfProgramIcon</string>
  <key>CFBundleIdentifier</key><string>uz.belf.client.desktop</string>
  <key>CFBundleName</key><string>BELF</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$Version</string>
  <key>CFBundleVersion</key><string>$Version</string>
  <key>LSMinimumSystemVersion</key><string>13.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
"@
    [IO.File]::WriteAllText(
        (Join-Path $desktopBundle "Contents\Info.plist"),
        $desktopInfo,
        [Text.UTF8Encoding]::new($false))
} else {
    Copy-Item -Path (Join-Path $desktopRoot "*") -Destination $payloadRoot -Recurse -Force
}
if ($RuntimeIdentifier.StartsWith("win-")) {
    # MSBuild uses the ICO as the executable resource and may omit the linked
    # Content item from a single-file publish. Keep a standalone copy for the
    # Photino window and the NSIS payload as well.
    Copy-Item -LiteralPath (Join-Path $clientRoot "assets\BelfProgramIcon.ico") `
        -Destination (Join-Path $payloadRoot "BelfProgramIcon.ico") -Force
}

dotnet publish (Join-Path $clientRoot "ActivationBootstrap\Belf.ActivationBootstrap.csproj") -c Release -r $RuntimeIdentifier -p:PublishAot=true -p:Version=$Version -p:DebugType=None -p:DebugSymbols=false -o $bootstrapRoot
Assert-NativeSuccess "Activation bootstrap publish"

$clientBinary = Join-Path $payloadRoot "BELF.Client$exeSuffix"
$installerBinary = Join-Path $installerBuildRoot "BELF.Installer$exeSuffix"
$bootstrapBinary = Join-Path $bootstrapRoot "BELF.ActivationBootstrap$exeSuffix"
foreach ($binary in @($clientBinary, $installerBinary, $bootstrapBinary)) {
    if (-not (Test-Path -LiteralPath $binary)) { throw "Native AOT binary was not published: $binary" }
}
$desktopBinary = if ($RuntimeIdentifier.StartsWith("osx-")) {
    Join-Path $payloadRoot "BELF.Desktop.app\Contents\MacOS\BELF.Desktop"
} else {
    Join-Path $payloadRoot "BELF.Desktop$exeSuffix"
}
if (-not (Test-Path -LiteralPath $desktopBinary)) {
    throw "Embedded desktop browser was not published: $desktopBinary"
}
$desktopIcon = if ($RuntimeIdentifier.StartsWith("win-")) {
    Join-Path $payloadRoot "BelfProgramIcon.ico"
} elseif ($RuntimeIdentifier.StartsWith("osx-")) {
    Join-Path $payloadRoot "BELF.Desktop.app\Contents\MacOS\BelfProgramIcon.svg"
} else {
    Join-Path $payloadRoot "BelfProgramIcon.svg"
}
if (-not (Test-Path -LiteralPath $desktopIcon)) {
    throw "BELF desktop icon was not published: $desktopIcon"
}
foreach ($runtimeConfig in @(
    (Join-Path $payloadRoot "BELF.Client.runtimeconfig.json"),
    (Join-Path $installerBuildRoot "BELF.Installer.runtimeconfig.json"),
    (Join-Path $bootstrapRoot "BELF.ActivationBootstrap.runtimeconfig.json")
)) {
    if (Test-Path -LiteralPath $runtimeConfig) {
        throw "Native AOT verification failed: runtimeconfig.json is present ($runtimeConfig)."
    }
}
Copy-Item -LiteralPath $bootstrapBinary -Destination $payloadRoot

$forbidden = Get-ChildItem -LiteralPath $payloadRoot -Recurse -File | Where-Object {
    $_.Extension -in ".pdb", ".cs", ".env", ".key" -or $_.Name -match "private|secret"
}
if ($forbidden) { throw "Forbidden files in client artifact: $($forbidden.FullName -join ', ')" }

# Signed in-app updates are currently serviced by the Windows updater. Linux
# and macOS use the platform installer package, avoiding Windows-only handoff.
if ($RuntimeIdentifier -eq "win-x64") {
    $privatePem = if ($UpdateSigningKeyPath) {
        Get-Content -LiteralPath $UpdateSigningKeyPath -Raw
    } else { $env:BELF_UPDATE_SIGNING_PRIVATE_PEM }
    if ($privatePem) {
        $rsa = [System.Security.Cryptography.RSA]::Create()
        try {
            $rsa.ImportFromPem($privatePem)
            [IO.File]::WriteAllText((Join-Path $payloadRoot "belf-update-public.pem"), $rsa.ExportSubjectPublicKeyInfoPem())
            $updatePayload = Join-Path $artifactRoot "update-payload"
            New-Item -ItemType Directory -Path $updatePayload -Force | Out-Null
            Copy-Item -Path (Join-Path $payloadRoot "*") -Destination $updatePayload -Recurse -Force
            $items = @(Get-ChildItem -LiteralPath $updatePayload -Recurse -File | Sort-Object FullName | ForEach-Object {
                [ordered]@{
                    path = [IO.Path]::GetRelativePath($updatePayload, $_.FullName).Replace('\', '/')
                    sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
                    size = $_.Length
                }
            })
            $manifest = [ordered]@{ version = $Version; runtime = $RuntimeIdentifier; files = $items } | ConvertTo-Json -Depth 5 -Compress
            $manifestBytes = [Text.Encoding]::UTF8.GetBytes($manifest)
            [IO.File]::WriteAllBytes((Join-Path $updatePayload "manifest.json"), $manifestBytes)
            $signature = $rsa.SignData($manifestBytes, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pss)
            [IO.File]::WriteAllText((Join-Path $updatePayload "manifest.sig"), [Convert]::ToBase64String($signature), [Text.Encoding]::ASCII)
            [IO.Compression.ZipFile]::CreateFromDirectory($updatePayload, (Join-Path $artifactRoot "BELF_Client_${Version}_${RuntimeIdentifier}_Update.zip"))
        } finally { $rsa.Dispose() }
    } else {
        Write-Warning "No update signing key supplied: no Windows update package was built."
    }
}

if (-not $SkipInstaller) {
    if ($RuntimeIdentifier -eq "win-x64") {
        $makensis = Get-Command makensis.exe -ErrorAction SilentlyContinue
        if (-not $makensis) { $makensis = Get-Command makensis -ErrorAction SilentlyContinue }
        if (-not $makensis) {
            $known = @(
                (Join-Path $env:ProgramFiles "NSIS\makensis.exe"),
                (Join-Path ${env:ProgramFiles(x86)} "NSIS\makensis.exe")
            ) | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
            if ($known) { $makensis = Get-Item -LiteralPath $known }
        }
        if (-not $makensis) { throw "NSIS compiler is not installed." }
        $makensisPath = if ($makensis.Source) { $makensis.Source } else { $makensis.FullName }
        $appIconPath = Join-Path $clientRoot "assets\BelfProgramIcon.ico"
        if (-not (Test-Path -LiteralPath $appIconPath)) { throw "Windows application icon is missing: $appIconPath" }

        $webView2Bootstrapper = if ($WebView2BootstrapperPath) {
            (Resolve-Path -LiteralPath $WebView2BootstrapperPath).Path
        } else {
            $prerequisiteRoot = Join-Path $artifactRoot "prerequisites"
            New-Item -ItemType Directory -Path $prerequisiteRoot -Force | Out-Null
            $downloadPath = Join-Path $prerequisiteRoot "MicrosoftEdgeWebview2Setup.exe"
            Invoke-WebRequest `
                -Uri "https://go.microsoft.com/fwlink/p/?LinkId=2124703" `
                -OutFile $downloadPath `
                -UseBasicParsing
            $downloadPath
        }
        if (-not (Test-Path -LiteralPath $webView2Bootstrapper)) {
            throw "Microsoft WebView2 bootstrapper is missing: $webView2Bootstrapper"
        }
        $webView2Signature = Get-AuthenticodeSignature -FilePath $webView2Bootstrapper
        if ($webView2Signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid -or
            $null -eq $webView2Signature.SignerCertificate -or
            $webView2Signature.SignerCertificate.Subject -notmatch "Microsoft Corporation") {
            throw "Microsoft WebView2 bootstrapper has an invalid Authenticode signature."
        }

        & $makensisPath "/INPUTCHARSET" "UTF8" "/DAppVersion=$Version" "/DBuildDir=$payloadRoot" "/DOutputDir=$artifactRoot" "/DAppIcon=$appIconPath" "/DWebView2Bootstrapper=$webView2Bootstrapper" (Join-Path $clientRoot "nsis\setup.nsi")
        Assert-NativeSuccess "NSIS compilation"
    } else {
        if ($RuntimeIdentifier.StartsWith("linux-")) {
            & bash (Join-Path $clientRoot "scripts\package-linux.sh") `
                $artifactRoot $payloadRoot $installerBinary $Version $RuntimeIdentifier `
                (Join-Path $clientRoot "assets\BelfProgramIcon.svg")
            Assert-NativeSuccess "Linux package creation"
        } elseif ($RuntimeIdentifier.StartsWith("osx-")) {
            & bash (Join-Path $clientRoot "scripts\package-macos.sh") `
                $artifactRoot $payloadRoot $installerBinary $Version $RuntimeIdentifier `
                (Join-Path $clientRoot "assets\BelfProgramIcon.ico")
            Assert-NativeSuccess "macOS package creation"
        }

        New-Item -ItemType Directory -Path (Join-Path $packageRoot "payload") -Force | Out-Null
        Copy-Item -LiteralPath $installerBinary -Destination $packageRoot
        Copy-Item -Path (Join-Path $payloadRoot "*") -Destination (Join-Path $packageRoot "payload") -Recurse -Force
        $archive = Join-Path $artifactRoot "BELF_Client_${Version}_${RuntimeIdentifier}.tar.gz"
        tar -czf $archive -C $packageRoot .
        Assert-NativeSuccess "Installer archive"
    }
}

Write-Host "BELF Client artifacts: $artifactRoot" -ForegroundColor Green
