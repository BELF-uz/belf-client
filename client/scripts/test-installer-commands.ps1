[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
if (-not $IsWindows) { throw "The installer command tests require Windows." }

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$outputDir = Join-Path $repoRoot "artifacts\client\installer-tests"
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null

$compiler = Get-Command makensis.exe -ErrorAction SilentlyContinue
if (-not $compiler) { $compiler = Get-Command makensis -ErrorAction SilentlyContinue }
if ($compiler) {
    $compilerPath = $compiler.Source
}
else {
    $compilerPath = @(
        (Join-Path ${env:ProgramFiles(x86)} "NSIS\makensis.exe"),
        (Join-Path $env:ProgramFiles "NSIS\makensis.exe")
    ) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (-not $compilerPath) { throw "NSIS compiler is not installed." }

& $compilerPath "/WX" "/INPUTCHARSET" "UTF8" "/DOutputDir=$outputDir" (Join-Path $repoRoot "client\tests\Installer\service-commands.nsi")
if ($LASTEXITCODE -ne 0) { throw "Installer command test compilation failed ($LASTEXITCODE)." }

$logPath = Join-Path $outputDir "service-command-tests.txt"
if (Test-Path -LiteralPath $logPath) { Remove-Item -LiteralPath $logPath -Force }
$test = Start-Process -FilePath (Join-Path $outputDir "service-command-tests.exe") -PassThru
if (-not $test.WaitForExit(30000)) {
    $test.Kill()
    throw "Installer command tests timed out."
}

$results = @(Get-Content -LiteralPath $logPath -Encoding Unicode)
$results | ForEach-Object { Write-Host $_ }
if ($test.ExitCode -ne 0 -or @($results | Where-Object { $_ -like "PASS *" }).Count -ne 8) {
    throw "Installer command tests failed ($($test.ExitCode))."
}
