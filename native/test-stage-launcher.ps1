# Validate stage launchers with mocked elevation and a harmless generated payload.
param([string]$ProKit)
$ErrorActionPreference = 'Stop'
$source = if ($ProKit) { Join-Path $ProKit 'ps4gpu' } else { Join-Path $PSScriptRoot '..\ps4gpu' }
$launcher = Get-Content -Raw -LiteralPath (Join-Path $source 'set-stage.cmd')
if ($launcher -match '(?im)^net session\b') { throw 'Stage launcher administrator detection depends on the Server service' }
if ($launcher -notmatch '(?m)^set "LiverpoolStageResult=%ERRORLEVEL%"\r?$' -or
    $launcher -notmatch '(?m)^exit /b %LiverpoolStageResult%\r?$' -or
    $launcher -notmatch '(?m)^if /I not "%~2"=="--no-pause" pause\r?$') {
    throw 'Stage launcher does not preserve its result across the optional pause'
}
$command = [regex]::Match($launcher, '(?m)^powershell\.exe .* -Command "(.+)"\r?$')
if (!$command.Success) { throw 'Cannot verify the stage launcher command' }
$launchText = $command.Groups[1].Value.Replace('\"', '"')
$identity = '[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)'
if (!$launchText.Contains($identity) -or !$launchText.Contains('& $env:LiverpoolStageScript -Stage ([int]$env:LiverpoolStage)')) {
    throw 'Unrecognized administrator or stage boundary'
}
$launchText = $launchText.Replace($identity, '(Test-IsAdministrator)').Replace('& $env:LiverpoolStageScript', 'Invoke-TestStage')
$launchText = $launchText.Replace('exit $LASTEXITCODE', 'return $LASTEXITCODE').Replace('exit $child.ExitCode', 'return $child.ExitCode').Replace('exit 1', 'return 1')
if ($launchText -match '\bexit\b|WindowsIdentity|WindowsPrincipal|&\s*\$env:|%~?[0-9]') { throw 'Unmocked stage launcher control flow' }
$tokens=$null
$parseErrors=$null
$ast = [System.Management.Automation.Language.Parser]::ParseInput($launchText,[ref]$tokens,[ref]$parseErrors)
if ($parseErrors.Count) { throw $parseErrors[0] }
foreach ($command in $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.CommandAst] },$true)) {
    if ($command.GetCommandName() -notin 'Test-IsAdministrator','Invoke-TestStage','Start-Process','Join-Path','Write-Host') {
        throw "Unmocked stage launcher command $($command.GetCommandName())"
    }
}
$plan = [scriptblock]::Create($launchText)
function Test-IsAdministrator { $mock.IdentityChecks++; return $mock.Admin }
function Invoke-TestStage {
    param([int]$Stage)
    if ($Stage -ne [int]$env:LiverpoolStage) { throw 'Stage changed during direct launch' }
    $mock.Direct++
    $global:LASTEXITCODE = $mock.ChildResult
}
function Write-Host { param($Message) $mock.Messages.Add([string]$Message) }
function Start-Process {
    param($FilePath,$Verb,$ArgumentList,[switch]$Wait,[switch]$PassThru)
    $mock.Elevations++
    if ($FilePath -ne (Join-Path $PSHOME 'powershell.exe') -or $Verb -ne 'RunAs' -or !$Wait -or !$PassThru -or
        $ArgumentList -ne ('-NoProfile -ExecutionPolicy Bypass -File "{0}" -Stage {1}' -f $env:LiverpoolStageScript,[int]$env:LiverpoolStage)) {
        throw 'Unexpected elevated stage command'
    }
    if ($mock.Cancel) { throw 'Elevation cancelled' }
    return [pscustomobject]@{ ExitCode=$mock.ChildResult }
}
$originalStage = $env:LiverpoolStage
$originalScript = $env:LiverpoolStageScript
$originalMarker = $env:LiverpoolStageTestMarker
$checks = 0
try {
    $env:LiverpoolStageScript = "C:\Recovery kit\O'Brien & drivers\set-stage.ps1"
    foreach ($stage in '0','8') {
        $env:LiverpoolStage = $stage
        foreach ($admin in $true,$false) {
            foreach ($childResult in 0,23,3010) {
                $mock = @{ Admin=$admin; ChildResult=$childResult; Cancel=$false; Direct=0; Elevations=0; IdentityChecks=0; Messages=[System.Collections.Generic.List[string]]::new() }
                $result = & $plan
                if ($result -ne $childResult -or $mock.IdentityChecks -ne 1 -or $mock.Direct -ne [int]$admin -or $mock.Elevations -ne [int](!$admin)) {
                    throw 'Stage launcher changed the result or repeated elevation'
                }
                $checks++
            }
        }
    }
    foreach ($stage in '','9','-1','00','0; Write-Output bad','0 & exit 0',"0`n") {
        $env:LiverpoolStage = $stage
        $mock = @{ Admin=$false; ChildResult=0; Cancel=$false; Direct=0; Elevations=0; IdentityChecks=0; Messages=[System.Collections.Generic.List[string]]::new() }
        $result = & $plan
        if ($result -ne 1 -or $mock.IdentityChecks -or $mock.Direct -or $mock.Elevations) { throw 'Invalid stage reached administrator detection or a child process' }
        $checks++
    }
    $env:LiverpoolStage = '8'
    $mock = @{ Admin=$false; ChildResult=0; Cancel=$true; Direct=0; Elevations=0; IdentityChecks=0; Messages=[System.Collections.Generic.List[string]]::new() }
    $result = & $plan
    if ($result -ne 1 -or $mock.Direct -or $mock.Elevations -ne 1) { throw 'Cancelled stage elevation was not reported' }
    $checks++
    Write-Output "PASS $checks simulated stage launcher results and input guards"

    $fixtureDir = Join-Path $env:TEMP ("Liverpool stage test\" + [Guid]::NewGuid().ToString('N') + "\O'Brien & drivers")
    New-Item -ItemType Directory -Path $fixtureDir -Force | Out-Null
    $fixtureLauncher = Join-Path $fixtureDir 'set-stage.cmd'
    $fixtureScript = Join-Path $fixtureDir 'set-stage.ps1'
    $env:LiverpoolStageTestMarker = Join-Path $fixtureDir 'stage.txt'
    $shellChecks = 0
    foreach ($admin in $true,$false) {
        $fixtureText = $launcher.Replace($identity, ('$' + $admin.ToString().ToLowerInvariant())).Replace('-Verb RunAs', '-WindowStyle Hidden')
        if ($fixtureText.Contains($identity) -or $fixtureText -match '-Verb\s+RunAs|Set-ItemProperty') { throw 'Unmocked command in stage shell fixture' }
        Set-Content -LiteralPath $fixtureLauncher -Value $fixtureText -Encoding ASCII
        foreach ($stage in 0,8) {
            foreach ($childResult in 0,23) {
                $payload = 'param([int]$Stage)' + [Environment]::NewLine + 'Set-Content -LiteralPath $env:LiverpoolStageTestMarker -Value $Stage' + [Environment]::NewLine + ('exit ' + $childResult)
                Set-Content -LiteralPath $fixtureScript -Value $payload -Encoding ASCII
                Set-Content -LiteralPath $env:LiverpoolStageTestMarker -Value 'NOT_EXECUTED' -Encoding ASCII
                $shellChild = Microsoft.PowerShell.Management\Start-Process -FilePath $env:ComSpec -ArgumentList ('/d /s /c ""{0}" {1} --no-pause"' -f $fixtureLauncher,$stage) -Wait -PassThru -WindowStyle Hidden
                if ($shellChild.ExitCode -ne $childResult -or (Get-Content -LiteralPath $env:LiverpoolStageTestMarker) -ne [string]$stage) { throw 'Stage shell fixture changed its argument or result' }
                $shellChecks++
            }
        }
        foreach ($stage in '9','-1','0; Write-Output bad','0 & exit 0') {
            Set-Content -LiteralPath $env:LiverpoolStageTestMarker -Value 'NOT_EXECUTED' -Encoding ASCII
            $shellChild = Microsoft.PowerShell.Management\Start-Process -FilePath $env:ComSpec -ArgumentList ('/d /s /c ""{0}" "{1}" --no-pause"' -f $fixtureLauncher,$stage) -Wait -PassThru -WindowStyle Hidden
            if ($shellChild.ExitCode -ne 1 -or (Get-Content -LiteralPath $env:LiverpoolStageTestMarker) -ne 'NOT_EXECUTED') { throw 'Invalid stage executed the shell payload' }
            $shellChecks++
        }
    }
    Write-Output "PASS $shellChecks harmless stage CMD and PowerShell quoting checks"
} finally {
    $env:LiverpoolStage = $originalStage
    $env:LiverpoolStageScript = $originalScript
    $env:LiverpoolStageTestMarker = $originalMarker
}
