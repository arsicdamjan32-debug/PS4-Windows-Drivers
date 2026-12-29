# Exercise the actual recovery script with mocked commands. No driver, service or registry access.
param([string]$ProKit)
$ErrorActionPreference = 'Stop'
$source = if ($ProKit) { Join-Path $ProKit 'ps4gpu' } else { $PSScriptRoot }
$text = Get-Content -Raw -LiteralPath (Join-Path $source 'uninstall.ps1')
$text = [regex]::Replace($text,'(?m)^\s*(?:Start-Transcript.*|Stop-Transcript.*)\r?$','')
$text = $text.Replace('exit 1', "throw 'TEST_UNINSTALL_FAILED'").Replace('exit 0','return')
if ($text -match '(?m)^\s*exit\b|(?:Start|Stop)-Transcript') { throw 'Unmocked recovery control flow' }
$tokens=$null
$parseErrors=$null
$ast=[System.Management.Automation.Language.Parser]::ParseInput($text,[ref]$tokens,[ref]$parseErrors)
if ($parseErrors.Count) { throw $parseErrors[0] }
$allowed=@('pnputil','sc.exe','Out-String','Write-Host','Get-PnpDevice','Format-Table','Out-Null')
foreach ($command in $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.CommandAst] },$true)) {
    if ($command.GetCommandName() -notin $allowed) { throw "Unmocked recovery command $($command.GetCommandName())" }
}
$plan=[scriptblock]::Create($text)
$listing=@'
Microsoft PnP Utility

Published Name: oem42.inf
Original Name: ps4gpu.inf
Provider Name: Liverpool

Published Name: oem43.inf
Original Name: other.inf
Provider Name: Other
'@
function pnputil {
    if ($args.Count -eq 1 -and $args[0] -eq '/enum-drivers') {
        $global:LASTEXITCODE=if ($case -eq 'enumerationFailure') { 5 } else { 0 }
        switch ($case) {
            'malformed' { return "Microsoft PnP Utility`nPublished Name: oem42.inf" }
            'unrecognized' { return 'Veröffentlichter Name: oem42.inf; Originalname: ps4gpu.inf' }
            'duplicate' { return $listing.Replace('other.inf','ps4hda.inf').Replace('oem43.inf','oem42.inf') }
            'noTarget' { return $listing.Replace('ps4gpu.inf','unrelated.inf') }
            'audioOnly' { return $listing.Replace('ps4gpu.inf','ps4hda.inf') }
            'secondDeleteFailure' { return $listing.Replace('other.inf','ps4hda.inf') }
            default { return $listing }
        }
    }
    if ($args.Count -ne 4 -or $args[0] -ne '/delete-driver' -or $args[1] -notin 'oem42.inf','oem43.inf' -or
        $args[2] -ne '/uninstall' -or $args[3] -ne '/force') { throw 'Unexpected package operation' }
    $mock.Deletes++
    $global:LASTEXITCODE=if ($case -eq 'deleteFailure' -or ($case -eq 'secondDeleteFailure' -and $mock.Deletes -eq 2)) { 5 }
        elseif ($case -eq 'restartRequired') { 3010 } else { 0 }
    return "MOCK package result $LASTEXITCODE"
}
function sc.exe {
    if ($args.Count -ne 2 -or $args[0] -ne 'delete' -or $args[1] -ne 'ps4gpu') { throw 'Unexpected service operation' }
    $mock.Services++
    $global:LASTEXITCODE=if ($case -eq 'serviceFailure') { 5 } elseif ($case -eq 'serviceAbsent') { 1060 } else { 0 }
    return "MOCK service result $LASTEXITCODE"
}
function Get-PnpDevice {
    param($Class)
    if ($Class -ne 'Display') { throw 'Unexpected device query' }
    if ($case -eq 'inventoryFailure') { throw 'Display inventory unavailable' }
}
function Write-Host { param($Message) $mock.Messages.Add([string]$Message) }

$failures=[System.Collections.Generic.List[string]]::new()
$cases=@(
    @('success',$true,1,1),
    @('restartRequired',$true,1,1),
    @('serviceAbsent',$true,1,1),
    @('inventoryFailure',$true,1,1),
    @('enumerationFailure',$false,0,0),
    @('malformed',$false,0,0),
    @('unrecognized',$false,0,0),
    @('duplicate',$false,0,0),
    @('noTarget',$false,0,0),
    @('audioOnly',$false,0,0),
    @('deleteFailure',$false,1,0),
    @('secondDeleteFailure',$false,2,0),
    @('serviceFailure',$false,1,1)
)
foreach ($fixture in $cases) {
    $case,$wantSuccess,$deletes,$services=$fixture
    $mock=@{ Deletes=0; Services=0; Messages=[System.Collections.Generic.List[string]]::new() }
    $success=$true
    try { & $plan | Out-Null } catch { if ($_.Exception.Message -ne 'TEST_UNINSTALL_FAILED') { throw }; $success=$false }
    if ($success -ne $wantSuccess) { $failures.Add("$case returned the wrong success state") }
    if ($mock.Deletes -ne $deletes -or $mock.Services -ne $services) { $failures.Add("$case performed an unverified package or service change") }
    if (!$wantSuccess -and ($mock.Messages -match '^Reboot now\.|^Removal accepted\.')) { $failures.Add("$case printed success advice") }
    if (!$wantSuccess -and !($mock.Messages -match '^FAILED:')) { $failures.Add("$case omitted the failure result") }
}
if ($failures.Count) { throw ($failures -join [Environment]::NewLine) }
Write-Output "PASS $($cases.Count) simulated uninstall results and operation guards"

# Verify the launcher without executing its elevation or recovery commands.
$launcher = Get-Content -Raw -LiteralPath (Join-Path $source 'uninstall.cmd')
if ($launcher -match '(?im)^net session\b') { throw 'Launcher administrator detection depends on the Server service' }
if ($launcher -notmatch '(?m)^set "LiverpoolUninstallResult=%ERRORLEVEL%"\r?$' -or
    $launcher -notmatch '(?m)^exit /b %LiverpoolUninstallResult%\r?$' -or
    $launcher -notmatch '(?m)^if /I not "%~1"=="--no-pause" pause\r?$') {
    throw 'Launcher does not preserve the recovery result across its optional pause'
}
$command = [regex]::Match($launcher, '(?m)^powershell\.exe .* -Command "(.+)"\r?$')
if (!$command.Success) { throw 'Cannot verify the recovery launcher command' }
$launchText = $command.Groups[1].Value.Replace('\"', '"')
$identity = '[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)'
if (!$launchText.Contains($identity) -or !$launchText.Contains('& $env:LiverpoolUninstallScript')) {
    throw 'Unrecognized administrator or recovery boundary'
}
$launchText = $launchText.Replace($identity, '(Test-IsAdministrator)').Replace('& $env:LiverpoolUninstallScript', 'Invoke-TestRecovery')
$launchText = $launchText.Replace('exit $LASTEXITCODE', 'return $LASTEXITCODE').Replace('exit $child.ExitCode', 'return $child.ExitCode').Replace('exit 1', 'return 1')
if ($launchText -match '\bexit\b|WindowsIdentity|WindowsPrincipal|&\s*\$env:') { throw 'Unmocked launcher control flow' }
$launchAst = [System.Management.Automation.Language.Parser]::ParseInput($launchText,[ref]$tokens,[ref]$parseErrors)
if ($parseErrors.Count) { throw $parseErrors[0] }
foreach ($command in $launchAst.FindAll({ param($node) $node -is [System.Management.Automation.Language.CommandAst] },$true)) {
    if ($command.GetCommandName() -notin 'Test-IsAdministrator','Invoke-TestRecovery','Start-Process','Join-Path','Write-Host') {
        throw "Unmocked launcher command $($command.GetCommandName())"
    }
}
$launchPlan = [scriptblock]::Create($launchText)
function Test-IsAdministrator { return $mock.Admin }
function Invoke-TestRecovery { $mock.Direct++; $global:LASTEXITCODE = $mock.ChildResult }
function Start-Process {
    param($FilePath,$Verb,$ArgumentList,[switch]$Wait,[switch]$PassThru)
    $mock.Elevations++
    if ($FilePath -ne (Join-Path $PSHOME 'powershell.exe') -or $Verb -ne 'RunAs' -or !$Wait -or !$PassThru -or
        $ArgumentList -ne ('-NoProfile -ExecutionPolicy Bypass -File "{0}"' -f $env:LiverpoolUninstallScript)) {
        throw 'Unexpected elevated recovery command'
    }
    if ($mock.Cancel) { throw 'Elevation cancelled' }
    return [pscustomobject]@{ ExitCode=$mock.ChildResult }
}
$launchCases = @(
    @($true,0,$false,0,1,0),
    @($true,1,$false,1,1,0),
    @($true,3010,$false,3010,1,0),
    @($false,0,$false,0,0,1),
    @($false,1,$false,1,0,1),
    @($false,3010,$false,3010,0,1),
    @($false,0,$true,1,0,1)
)
$originalScript = $env:LiverpoolUninstallScript
try {
    $env:LiverpoolUninstallScript = "C:\Recovery kit\O'Brien & drivers\uninstall.ps1"
    foreach ($fixture in $launchCases) {
        $admin,$childResult,$cancel,$wantResult,$direct,$elevations = $fixture
        $mock = @{ Admin=$admin; ChildResult=$childResult; Cancel=$cancel; Direct=0; Elevations=0; Messages=[System.Collections.Generic.List[string]]::new() }
        $result = & $launchPlan
        if ($result -ne $wantResult -or $mock.Direct -ne $direct -or $mock.Elevations -ne $elevations) {
            throw 'Launcher returned the wrong result or repeated its elevation request'
        }
    }
} finally { $env:LiverpoolUninstallScript = $originalScript }
Write-Output "PASS $($launchCases.Count) simulated launcher results and elevation guards"

# Exercise the Windows command-line quoting with a harmless payload. The copied
# launcher cannot elevate and points only to the generated exit-code fixture.
$fixtureDir = Join-Path $env:TEMP ("Liverpool uninstall test\" + [Guid]::NewGuid().ToString('N') + "\O'Brien & drivers")
New-Item -ItemType Directory -Path $fixtureDir -Force | Out-Null
$fixtureLauncher = Join-Path $fixtureDir 'uninstall.cmd'
$fixtureScript = Join-Path $fixtureDir 'uninstall.ps1'
$shellChecks = 0
foreach ($admin in $true,$false) {
    $fixtureText = $launcher.Replace($identity, ('$' + $admin.ToString().ToLowerInvariant())).Replace('-Verb RunAs', '-WindowStyle Hidden')
    if ($fixtureText.Contains($identity) -or $fixtureText -match '-Verb\s+RunAs|pnputil|sc\.exe') {
        throw 'Unmocked command in launcher shell fixture'
    }
    Set-Content -LiteralPath $fixtureLauncher -Value $fixtureText -Encoding ASCII
    foreach ($childResult in 0,23) {
        Set-Content -LiteralPath $fixtureScript -Value ('exit ' + $childResult) -Encoding ASCII
        $shellChild = Microsoft.PowerShell.Management\Start-Process -FilePath $env:ComSpec -ArgumentList ('/d /s /c ""{0}" --no-pause"' -f $fixtureLauncher) -Wait -PassThru -WindowStyle Hidden
        if ($shellChild.ExitCode -ne $childResult) { throw "Shell fixture returned $($shellChild.ExitCode) instead of $childResult" }
        $shellChecks++
    }
}
Write-Output "PASS $shellChecks harmless CMD and PowerShell quoting checks"
