# Only run the private, non-admin build made by setup/build.py --smoke.
[CmdletBinding()]
param([string]$OutputDirectory, [switch]$PanelChecks)
$ErrorActionPreference = 'Stop'
if (-not $OutputDirectory) { $OutputDirectory = Join-Path (Split-Path $PSScriptRoot -Parent) 'build\setup95' }
$dir = (Resolve-Path -LiteralPath $OutputDirectory).Path
$exe = Join-Path $dir 'Smoke-Liverpool.exe'
$root = Join-Path $dir 'PrivateInstall'
$list = Join-Path $dir 'Smoke-Liverpool.manifest'
if (Test-Path -LiteralPath $root) { throw 'Use a clean output directory for the installer smoke test.' }
$hashes = Get-Content -LiteralPath $list
$expected = $hashes.Count + 1
$shell = New-Object -ComObject WScript.Shell
function Invoke-LiverpoolSmoke([string]$name, [string]$options, [int]$code=0, [string]$wizard='') {
    $log = Join-Path $dir ($name + '.log')
    $program = if ($name -eq 'remove') { Join-Path $root 'unins000.exe' } else { $exe }
    $arguments = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="' + $log + '" ' + $options
    $p = Start-Process -FilePath $program -WindowStyle Hidden -Wait -PassThru -ArgumentList $arguments
    if ($p.ExitCode -ne $code) { throw "Unexpected $name exit code $($p.ExitCode). See $log" }
    $text = Get-Content -LiteralPath $log -Raw
    if ($text -match 'Exception message:|Internal error:|Verification error for') { throw "Unexpected error in $log" }
    if ($name -eq 'remove') { return }
    if ($wizard -and $text -notmatch $wizard) { throw "Wrong wizard action or device advice in $log" }
    $count = if ($code -eq 0) { $expected } else { $expected - 1 }
    if (-not $text.Contains("Liverpool verified files $count of $expected")) { throw "Missing verification result in $log" }
    if ($code -eq 0 -and $text.Contains('Verification failed for')) { throw "Hash failure in $log" }
    Write-Output "PASS $name with $count of $expected verified, exit $code"
}
function Test-LiverpoolLink([string]$relative, [string]$binary, [string]$parameters='') {
    $path = Join-Path $root ('Links\' + $relative + '.lnk')
    if (-not $binary) {
        if (Test-Path -LiteralPath $path) { throw "Unexpected shortcut $relative" }
        return
    }
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing shortcut $relative" }
    $link = $shell.CreateShortcut($path)
    if ($link.TargetPath -ne "$root\Panel\$binary" -or $link.Arguments -ne $parameters -or $link.WorkingDirectory -ne "$root\Panel") {
        throw "Bad shortcut $relative ($($link.TargetPath) $($link.Arguments))"
    }
    Write-Output "PASS $relative opens $binary $parameters"
}
function Test-LiverpoolFiles {
    if ((Get-FileHash -LiteralPath $list).Hash -ne (Get-FileHash -LiteralPath "$root\SHA256SUMS.txt").Hash) { throw 'Wrong manifest' }
    foreach ($line in $hashes) {
        $hash,$name = $line -split '  ',2
        if ((Get-FileHash -LiteralPath (Join-Path $root $name)).Hash -ne $hash) { throw "Bad installed file $name" }
    }
    Write-Output "PASS independent SHA-256 validation of $expected files"
}
Invoke-LiverpoolSmoke 'first' ''
Test-LiverpoolFiles
if ($PanelChecks) {
    # Exercise the exact compiled panel in the public manifest. A second
    # compiler invocation can give the same sources a new module ID.
    $published = Join-Path $dir 'Liverpool-Setup-v0.9.5-x64.manifest'
    if ((Get-FileHash -LiteralPath $list).Hash -ne (Get-FileHash -LiteralPath $published).Hash) {
        throw 'Private test payload differs from the release payload.'
    }
    $report = Join-Path (Split-Path $dir -Parent) ('panel-' + [guid]::NewGuid().ToString('N') + '.txt')
    foreach ($binary in 'Liverpool.exe','Compact.exe') {
        $arguments = if ($binary -eq 'Liverpool.exe') { '--self-test "' + $report + '"' } else { '--self-test' }
        $p = Start-Process -FilePath (Join-Path $root "Panel\$binary") -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
        if ($p.ExitCode -ne 0) { throw "Packaged $binary checks failed with code $($p.ExitCode). See $report" }
        Write-Output "PASS packaged $binary --self-test"
    }
    $results = Get-Content -LiteralPath $report
    if ($results -match '^FAIL' -or -not ($results -match '^PASS')) { throw "Invalid test results in $report" }
    Write-Output "PASS $(($results -match '^PASS').Count) packaged panel checks in $report"
    Test-LiverpoolFiles
}
Test-LiverpoolLink 'Desktop\Liverpool Graphics' 'Liverpool.exe'
Test-LiverpoolLink 'Start\Liverpool Graphics' 'Liverpool.exe'
Test-LiverpoolLink 'Start\GPU setup' 'Liverpool.exe' '--setup'
Test-LiverpoolLink 'Start\Liverpool Compact' 'Compact.exe'
Test-LiverpoolLink 'Startup\Liverpool Graphics' ''
# Corrupt one harmless file, then verify repair and both shortcut choices.
[IO.File]::WriteAllText("$root\INSTALL.md", 'damaged fixture')
Invoke-LiverpoolSmoke 'repair' '/TASKS="tray" /TestPro=1' -wizard 'Liverpool wizard Repair / PS4 Pro +/ +1002:9924'
Test-LiverpoolFiles
Test-LiverpoolLink 'Startup\Liverpool Graphics' 'Liverpool.exe' '--tray'
Test-LiverpoolLink 'Desktop\Liverpool Graphics' ''
Invoke-LiverpoolSmoke 'compact' '/TestCompact=1 /TASKS="desktop"' -wizard 'Liverpool wizard Repair / Compact mode'
Test-LiverpoolLink 'Desktop\Liverpool Graphics' 'Compact.exe'
Test-LiverpoolLink 'Start\Liverpool Graphics' 'Compact.exe'
Test-LiverpoolLink 'Startup\Liverpool Graphics' ''
Test-LiverpoolLink 'Start\GPU setup' ''
# Inject a mismatched expected digest. No damaged files are actually executed.
Invoke-LiverpoolSmoke 'mismatch' '/TestMismatch=1 /TestSlim=1' 12 -wizard 'Liverpool wizard Repair / PS4 Slim +/ +1002:9923.*PS4F firmware, Test Mode'
Invoke-LiverpoolSmoke 'restore' '/TASKS="desktop" /TestOffline=1 /TestUpgrade=1' -wizard 'Liverpool wizard Update / Panel only +/ +No PS4 GPU detected'
Test-LiverpoolLink 'Desktop\Liverpool Graphics' 'Liverpool.exe'
Test-LiverpoolLink 'Start\GPU setup' 'Liverpool.exe' '--setup'
Test-LiverpoolFiles
Invoke-LiverpoolSmoke 'remove' ''
for ($i=0; $i -lt 50 -and (Test-Path -LiteralPath $root); $i++) { Start-Sleep -Milliseconds 100 }
if (Test-Path -LiteralPath $root) { throw 'Private uninstall left files behind' }
Write-Output 'PASS uninstall removed all application files and test shortcuts'
