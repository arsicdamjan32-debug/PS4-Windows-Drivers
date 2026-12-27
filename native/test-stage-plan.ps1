# Test only. Device access, registry writes, locking and the transcript are all simulated.
param([string]$ProKit)
$ErrorActionPreference = 'Stop'
$root = if ($ProKit) { $ProKit } else { Join-Path $PSScriptRoot '..' }
$text = Get-Content -Raw -LiteralPath (Join-Path $root 'ps4gpu/set-stage.ps1')
[void][scriptblock]::Create($text)
$text = $text.Replace('exit 1','throw').Replace('Start-Transcript -Path (Join-Path $PSScriptRoot ''set-stage.log'') -Force | Out-Null','').Replace('Stop-Transcript | Out-Null','')
$text = $text.Replace('[System.Threading.Mutex]::new($false, ''Global\LiverpoolPs4GpuStageRequest'')','(New-TestMutex)')
if ($text -match 'Transcript|\bexit\b|\[System.Threading.Mutex\]' -or $text -notmatch 'New-TestMutex') { throw 'Unexpected stage script layout' }
$plan = [scriptblock]::Create($text)
$displayKey = '{4d36e968-e325-11ce-bfc1-08002be10318}\0000'
$driverPath = "HKLM:\SYSTEM\CurrentControlSet\Control\Class\$displayKey"
$routePath = 'HKLM:\SOFTWARE\amdgpu-wddm\DesktopRouter'
$statePath = 'HKLM:\SYSTEM\CurrentControlSet\Services\ps4gpu\SharedState\StateV2'
$activePath = "$statePath\Generations\$('a' * 32)"
$oldPath = "$statePath\Generations\$('b' * 32)"
$checks = 0

function New-TestMutex {
    $lock = [pscustomobject]@{ Held=$false; Busy=($fault -eq 'busy'); Closed=$false }
    $lock | Add-Member ScriptMethod WaitOne { $this.Held = -not $this.Busy; return $this.Held }
    $lock | Add-Member ScriptMethod ReleaseMutex { $this.Held = $false }
    $lock | Add-Member ScriptMethod Dispose { $this.Closed = $true }
    $mock.Lock = $lock
    return $lock
}
function Get-PnpDevice([switch]$PresentOnly, $Class) {
    foreach ($id in $ids) { [pscustomobject]@{ InstanceId="PCI\VEN_1002&DEV_$id&SUBSYS_12341002\1" } }
}
function Get-PnpDeviceProperty($InstanceId, $KeyName) {
    if ($KeyName -eq 'DEVPKEY_Device_Service') { return @{Data=$service} }
    if ($fault -eq 'badKey') { return @{Data='..\other'} }
    return @{Data=$displayKey}
}
function Get-Random($Minimum, $Maximum) {
    if ($fault -eq 'zeroToken') { return 0 }
    if ($fault -eq 'sameToken') { return 91 }
    return 12345
}
function Get-ItemProperty($LiteralPath, $Name) {
    if ($LiteralPath -eq $routePath) { return [pscustomobject]$mock.Router }
    if ($LiteralPath -eq $driverPath) {
        if ($mock.Writes.Count -and !$Name) {
            if ($fault -eq 'driverChanged') { $mock.Driver.DriverVersion='1.0.0.0' }
            if ($fault -eq 'pairChanged') { $mock.Driver.Ps4GpuRequestArm++ }
            if ($fault -eq 'stageChanged') { $mock.Driver.Ps4GpuStage=7 }
        }
        return [pscustomobject]$mock.Driver
    }
    if ($LiteralPath -eq $statePath -and $Name -eq 'Active') {
        $mock.Reads++
        if ($fault -eq 'missingState') { throw 'Missing StateV2' }
        if ($fault -eq 'badActive') { return @{Active='..\other'} }
        if ($fault -eq 'switch' -and $mock.Reads -gt 1) { return @{Active='b' * 32} }
        return @{Active='a' * 32}
    }
    if ($LiteralPath -eq $activePath -and $Name -eq 'Ready') { return @{Ready=$mock.Ready} }
    throw "Unexpected read $LiteralPath $Name"
}
function Get-Item($LiteralPath) {
    if ($LiteralPath -eq "$activePath\Data") {
        if ($fault -eq 'guardChanged' -and $mock.Writes.Count) { $mock.Data.UnconfirmedStarts=1 }
        $values = $mock.Data
    } elseif ($LiteralPath -eq "$oldPath\Data") { $values = $mock.Old }
    else { throw "Unexpected data key $LiteralPath" }
    $item = [pscustomobject]@{ Values=$values }
    $item | Add-Member ScriptMethod GetValue { param($name) return $this.Values[$name] }
    $item | Add-Member ScriptMethod GetValueNames { return [string[]]$this.Values.Keys }
    $item | Add-Member ScriptMethod Dispose {}
    return $item
}
function Set-ItemProperty($LiteralPath, $Name, $Type, $Value) {
    if ($LiteralPath -eq $routePath) {
        if (!$mock.Lock.Held -or $mock.Driver.Ps4GpuStage -ne 0 -or $mock.Data.Ps4GpuFullTableArm -or
            $Name -ne 'DwmForceCpu' -or $Type -ne 'DWord' -or $Value -ne 1) { $mock.Unsafe=$true }
        $mock.Router.DwmForceCpu=$Value
        return
    }
    $mock.Writes.Add($Name)
    $qword = $Name -in 'Ps4GpuRequestTime','Ps4GpuResetTime'
    if (!$mock.Lock.Held -or $LiteralPath -ne $driverPath -or
        ($qword -and ($Type -ne 'QWord' -or $Value -isnot [long])) -or
        (!$qword -and ($Type -ne 'DWord' -or $Value -isnot [int]))) { $mock.Unsafe=$true }
    if ($fault -eq "type-$Name") { $Value = [string]$Value }
    if ($fault -eq "value-$Name") { $Value++ }
    $mock.Driver[$Name] = $Value
}
function Test-Path($LiteralPath) { return $fault -ne 'missingState' }
function Get-ChildItem($LiteralPath) {
    if ($LiteralPath -ne "$statePath\Generations") { throw 'Unexpected enumeration' }
    @{PSPath=$activePath}
    @{PSPath=$oldPath}
}
function Remove-ItemProperty($LiteralPath, $Name) {
    if ($LiteralPath -eq $driverPath -and $Name -eq 'Ps4GpuRecoverArm' -and $mock.Lock.Held) {
        $mock.Driver.Remove($Name);return
    }
    $mock.Removed.Add($LiteralPath)
    if (!$mock.Lock.Held -or $Name -ne 'Ps4GpuFullTableArm') { $mock.Unsafe=$true }
    if ($fault -eq 'disarmFailed') { return }
    if ($LiteralPath -eq "$activePath\Data") { $mock.Data.Remove($Name) }
    elseif ($LiteralPath -eq "$oldPath\Data") { $mock.Old.Remove($Name) }
    else { throw 'Unexpected disarm target' }
}
function Write-Host($Message) {}

function Test-StagePlan($ids, $stage, $should, $version='1.0.13.0', $service='ps4gpu', $fault='') {
    $mock = @{
        Router=@{ DwmForceCpu=0; RequireKmdSwitches=0; DirectFlipFront=0 }
        Driver=@{DriverVersion=$version; Ps4GpuStage=0; Ps4GpuStageArm=91}
        Data=@{UnconfirmedStarts=0}; Old=@{Ps4GpuFullTableArm=11; UnconfirmedStarts=1}
        Ready=2; Reads=0; Unsafe=$false
        Writes=[System.Collections.Generic.List[string]]::new()
        Removed=[System.Collections.Generic.List[string]]::new()
    }
    if ($stage -eq 0) {
        $mock.Driver.Ps4GpuStage=8
        $mock.Data=@{UnconfirmedStarts=2; Ps4GpuStageTrying=0x107; Ps4GpuStageTryingArm=91; Ps4GpuFullTableArm=91}
    }
    switch ($fault) {
        'partial'     { $mock.Router.HostedClients='custom'; $mock.Data.Remove('Ps4GpuStageTryingArm') }
        'foreign'     { $mock.Data.Ps4GpuStageTryingArm=92 }
        'badLevel'    { $mock.Data.Ps4GpuStageTrying=0x207 }
        'stringLevel' { $mock.Data.Ps4GpuStageTrying='7' }
        'negative'    { $mock.Data.Ps4GpuStageTryingArm=-1; $mock.Driver.Ps4GpuStageArm=-1 }
        'stageOnly'   { $mock.Data.Ps4GpuStageTrying=1 }
        'stale'       { $mock.Driver.Ps4GpuRecoverArm=19 }
        'install'     { $mock.Driver.Ps4GpuInstallArm=12345 }
        'repeat'      { $mock.Driver.Ps4GpuStage=8 }
        'diagnostic'  { $mock.Driver.Ps4GpuStage=7 }
        'stageType'   { $mock.Driver.Ps4GpuStage='0' }
        'stageAbsent' { $mock.Driver.Remove('Ps4GpuStage') }
        'wrongSchema' { $mock.Ready=1 }
        'schemaType'  { $mock.Ready=[long]2 }
        'countAbsent' { $mock.Data.Remove('UnconfirmedStarts') }
        'countType'   { $mock.Data.UnconfirmedStarts='0' }
        'unconfirmed' { $mock.Data.UnconfirmedStarts=1 }
        'fullArm'     { $mock.Data.Ps4GpuFullTableArm=11 }
        'trying'      { $mock.Data.Ps4GpuStageTrying=7 }
        'tryingArm'   { $mock.Data.Ps4GpuStageTryingArm=91 }
        'handled'     { $mock.Data.Ps4GpuStageTrying=0x107; $mock.Data.Ps4GpuStageTryingArm=11 }
    }
    $oldLevel=$mock.Data.Ps4GpuStageTrying; $oldAttempt=$mock.Data.Ps4GpuStageTryingArm
    $ok = $true
    $start = [DateTime]::UtcNow.ToFileTimeUtc()
    try { & $plan -Stage $stage } catch { $ok=$false; $reason=$_ }
    $label = "Model $ids, driver $version, stage $stage, fault '$fault'"
    if ($ok -ne $should) { throw "$label returned $ok. $reason" }
    if ($mock.Unsafe -or ($mock.Lock -and ($mock.Lock.Held -or !$mock.Lock.Closed))) { throw "$label unsafe write or lock handling" }
    if ($stage -ne 0 -and $mock.Removed.Count) { throw "$label altered shared state" }
    if (!$should) {
        if ($fault -match '^(type|value)-(.*)$') {
            if ($mock.Writes[-1] -ne $Matches[2]) { throw "$label missed readback failure" }
        } elseif ($fault -in 'driverChanged','pairChanged','stageChanged','guardChanged') {
            if ($mock.Writes.Count -ne 3 -or $mock.Writes.Contains('Ps4GpuStage')) { throw "$label published a partial request" }
        } elseif ($fault -eq 'disarmFailed') {
            if ($mock.Driver.Ps4GpuStage -ne 0 -or !$mock.Removed.Count) { throw "$label did not attempt recovery" }
        } elseif ($mock.Writes.Count -or $mock.Removed.Count) { throw "$label unexpected registry changes" }
    } elseif ($stage -eq 0) {
        $restore=([Environment]::Is64BitProcess -and $ids -eq '9924' -and $version -eq '1.1.0.8' -and $fault -notin 'partial','missingState')
        if (($mock.Router.DwmForceCpu -eq 1) -ne $restore) { throw "$label incorrect desktop recovery" }
        $matched=$fault -in '','stageOnly','stale'
        $expected='Ps4GpuStage,Ps4GpuResetTime'
        if ($matched) { $expected+=',Ps4GpuRecoverArm' }
        if (($mock.Writes -join ',') -ne $expected -or $mock.Driver.Ps4GpuStage -ne 0 -or $mock.Driver.Ps4GpuResetTime -lt $start -or
            ($matched -and $mock.Driver.Ps4GpuRecoverArm -ne 91) -or (!$matched -and $null -ne $mock.Driver.Ps4GpuRecoverArm)) { throw "$label failed recovery" }
        if ($fault -ne 'missingState' -and ($mock.Removed.Count -ne 2 -or $mock.Data.Ps4GpuFullTableArm -or $mock.Old.Ps4GpuFullTableArm)) { throw "$label failed disarm" }
        if ($mock.Data.UnconfirmedStarts -ne 2 -or $mock.Data.Ps4GpuStageTrying -ne $oldLevel -or $mock.Data.Ps4GpuStageTryingArm -ne $oldAttempt) { throw "$label erased the guard" }
    } else {
        if ($null -ne $mock.Driver.Ps4GpuRecoverArm) { throw "$label stale recovery marker" }
        $order = if ($stage -eq 8) { 'Ps4GpuStageArm,Ps4GpuRequestTime,Ps4GpuRequestArm,Ps4GpuStage' } else { 'Ps4GpuStageArm,Ps4GpuStage' }
        if (($mock.Writes -join ',') -ne $order -or $mock.Driver.Ps4GpuStage -ne $stage -or $mock.Driver.Ps4GpuStageArm -ne 12345 -or $mock.Reads -lt 4) { throw "$label invalid request" }
        if ($stage -eq 8 -and ($mock.Driver.Ps4GpuRequestArm -ne $mock.Driver.Ps4GpuStageArm -or
                $mock.Driver.Ps4GpuRequestTime -lt $start -or $mock.Driver.Ps4GpuRequestTime -gt [DateTime]::UtcNow.ToFileTimeUtc())) { throw "$label invalid request timestamp or arm" }
    }
    $script:checks++
}

foreach ($id in '9920','9922','9923') {
    Test-StagePlan $id 0 (!$ProKit)
    Test-StagePlan $id 8 (!$ProKit)
    Test-StagePlan $id 8 $false '1.1.0.8'
    if (!$ProKit) {
        foreach ($minor in 2..12) {
            Test-StagePlan $id 8 $false "1.0.$minor.0"
            Test-StagePlan $id 0 $true "1.0.$minor.0"
        }
    }
}
foreach ($minor in 0..7) {
    Test-StagePlan '9924' 8 $false "1.1.0.$minor"
    Test-StagePlan '9924' 0 $true "1.1.0.$minor"
}
Test-StagePlan '9924' 1 $false '1.1.0.4'
Test-StagePlan '9924' 8 $false '1.1.0.5'
Test-StagePlan '9924' 0 $true '1.1.0.5'
Test-StagePlan '9924' 8 $false '1.0.13.0'
Test-StagePlan '9924' 8 $false '1.0.0.10' 'ps4dod'
Test-StagePlan '9924' 0 $false '1.0.0.10' 'ps4dod'
Test-StagePlan @('9920','9924') 8 $false '1.1.0.8'
Test-StagePlan @('9920','9923') 8 $false
Test-StagePlan '9921' 8 $false
Test-StagePlan '99230' 8 $false
Test-StagePlan '9922' 8 $false '1.0.13.0' 'ps4dod'
foreach ($level in 0..8) { Test-StagePlan '9924' $level $true '1.1.0.8' }
foreach ($fault in 'busy','badKey','repeat','diagnostic','stageType','stageAbsent','missingState','badActive','switch',
        'wrongSchema','schemaType','countAbsent','countType','unconfirmed','fullArm','trying','tryingArm','handled',
        'zeroToken','sameToken','driverChanged','pairChanged','stageChanged','guardChanged') {
    Test-StagePlan '9924' 8 $false '1.1.0.8' -fault $fault
}
foreach ($name in 'Ps4GpuStageArm','Ps4GpuRequestTime','Ps4GpuRequestArm','Ps4GpuStage') {
    Test-StagePlan '9924' 8 $false '1.1.0.8' -fault "type-$name"
    Test-StagePlan '9924' 8 $false '1.1.0.8' -fault "value-$name"
}
Test-StagePlan '9924' 7 $false '1.1.0.8' -fault 'handled'
Test-StagePlan '9924' 0 $true '1.1.0.4' -fault 'missingState'
Test-StagePlan '9924' 0 $false '1.1.0.4' -fault 'disarmFailed'
foreach ($fault in 'partial','foreign','badLevel','stringLevel','negative','stageOnly','stale','badActive','switch','wrongSchema') {
    Test-StagePlan '9924' 0 $true '1.1.0.8' -fault $fault
}
Test-StagePlan '9924' 8 $true '1.1.0.8' -fault 'stale'
Test-StagePlan '9924' 8 $false '1.1.0.8' -fault 'install'
Write-Output "PASS $checks simulated stage changes and refusals"
