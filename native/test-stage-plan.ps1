# Test only. Device access, registry writes, locking and the transcript are all simulated.
param([string]$ProKit)
$ErrorActionPreference = 'Stop'
$root = if ($ProKit) { $ProKit } else { Join-Path $PSScriptRoot '..' }
$text = Get-Content -Raw -LiteralPath (Join-Path $root 'ps4gpu/set-stage.ps1')
[void][scriptblock]::Create($text)
$text = $text.Replace('exit 1','throw').Replace('Start-Transcript -Path (Join-Path $PSScriptRoot ''set-stage.log'') -Force | Out-Null','').Replace('Stop-Transcript | Out-Null','')
$text = $text.Replace('[System.Threading.Mutex]::new($false, ''Global\LiverpoolPs4GpuStageRequest'')','(New-TestMutex)')
if ($text -match 'Transcript|\bexit\b|\[System.Threading.Mutex\]' -or $text -notmatch 'New-TestMutex') { throw 'Unexpected stage script layout' }
# Replace the entire Windows boundary before running the plan. Fail closed
# if any real native calls remain reachable in a mock run.
$text = [regex]::Replace($text,'(?s)# BEGIN NATIVE.*?# END NATIVE','')
if ($text -match 'Add-Type|RegFlushKey|GetTickCount64|RegistryKey|SafeRegistryHandle') { throw 'Unmocked native access' }
$plan = [scriptblock]::Create($text)
function Get-StageUptime { return 300000L }
function Sync-StageKey($Path) {
    if (!$mock.Lock.Held -or $Path -notin $driverPath,$routePath,"$activePath\Data","$oldPath\Data") { $mock.Unsafe=$true }
    $mock.Flush++
    if ($fault -eq "flush$($mock.Flush)") { throw 'Simulated flush failure' }
    if ($fault -eq 'replaceToken' -and $mock.Flush -eq 1) { $mock.Driver.Ps4GpuStageArm=712 }
    if ($fault -eq 'afterCommit' -and $mock.Flush -eq 2) { $mock.Driver.Ps4GpuRequestArm=876; $mock.Driver.Ps4GpuStageArm=876 }
}
function Set-RecordWord([byte[]]$bytes,$offset,[uint32]$value) {
    [BitConverter]::GetBytes($value).CopyTo($bytes,$offset)
}
function Set-RecordStamp([byte[]]$bytes,$offset,[long]$value) {
    [BitConverter]::GetBytes($value).CopyTo($bytes,$offset)
}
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
    foreach ($id in $ids) { [pscustomobject]@{ Status=$(if ($fault -eq "failedPnp") { "Error" } else { "OK" }); InstanceId="PCI\VEN_1002&DEV_$id&SUBSYS_12341002\1" } }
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
            if ($fault -eq 'pairChanged' -and $mock.Driver.Ps4GpuRequestArm -eq 12345) { $mock.Driver.Ps4GpuRequestArm++ }
            if ($fault -eq 'resetChanged') { $mock.Driver.Ps4GpuResetTime=[DateTime]::UtcNow.ToFileTimeUtc() }
            if ($fault -eq 'startChanged') { $mock.Driver.Ps4DisplayStart[8]=2 }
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
    if ($fault -eq 'restorePrev' -and $Name -eq 'Ps4GpuStage' -and $Value -eq 8) { throw 'Commit interrupted' }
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
    if ($LiteralPath -eq $driverPath -and $Name -in 'Ps4GpuRecoverArm','Ps4GpuRequestArm','Ps4GpuRequestTime','Ps4GpuStageArm' -and $mock.Lock.Held) {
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

function Test-StagePlan($ids, $stage, $should, $version='1.0.16.0', $service='ps4gpu', $fault='') {
    $mock = @{
        Router=@{ DwmForceCpu=0; RequireKmdSwitches=0; DirectFlipFront=0 }
        Driver=@{DriverVersion=$version; Ps4GpuStage=0; Ps4GpuStageArm=91}
        Data=@{UnconfirmedStarts=0}; Old=@{Ps4GpuFullTableArm=11; UnconfirmedStarts=1}
        Ready=2; Reads=0; Unsafe=$false; Flush=0
        Writes=[System.Collections.Generic.List[string]]::new()
        Removed=[System.Collections.Generic.List[string]]::new()
    }
    if ($stage -eq 0) {
        $mock.Driver.Ps4GpuStage=8
        $mock.Data=@{UnconfirmedStarts=2; Ps4GpuStageTrying=0x107; Ps4GpuStageTryingArm=91; Ps4GpuFullTableArm=91}
    }
    $id=[string]@($ids)[0]
    $pci=[Convert]::ToUInt32(($id.Substring(0,4)+'1002'),16)
    $display=[byte[]]::new(72);$engine=[byte[]]::new(24)
    Set-RecordWord $display 0 0x50533401
    Set-RecordWord $engine 0 0x50534701
    Set-RecordWord $display 4 $pci
    Set-RecordWord $engine 4 $pci
    Set-RecordWord $display 8 3
    Set-RecordWord $display 20 1920
    Set-RecordWord $display 24 1080
    Set-RecordWord $display 28 7680
    $stamp=[DateTime]::UtcNow.AddSeconds(-3).ToFileTimeUtc()
    Set-RecordStamp $display 32 $stamp
    Set-RecordStamp $engine 16 ($stamp-1)
    $mock.Driver.Ps4DisplayStart=$display
    $mock.Driver.Ps4EngineStart=$engine
    switch ($fault) {
        'resetNow'    { $mock.Driver.Ps4GpuResetTime=$stamp }
        'resetOld'    { $mock.Driver.Ps4GpuResetTime=$stamp-6000000000L }
        'resetFuture' { $mock.Driver.Ps4GpuResetTime=$stamp+6000000000L }
        'resetType'   { $mock.Driver.Ps4GpuResetTime=1 }
        'resetZero'   { $mock.Driver.Ps4GpuResetTime=0L }
        'noDisplay'   { $mock.Driver.Remove('Ps4DisplayStart') }
        'noEngine'    { $mock.Driver.Remove('Ps4EngineStart') }
        'badDisplay'  { $display[0]=0 }
        'badEngine'   { $engine[0]=0 }
        'short'       { $mock.Driver.Ps4DisplayStart=[byte[]]::new(71) }
        'notBinary'   { $mock.Driver.Ps4EngineStart='unknown' }
        'wrongPci'    { $display[7]=1 }
        'wrongEngine' { $engine[7]=1 }
        'pending'     { $display[8]=2 }
        'badPitch'    { Set-RecordWord $display 28 4096 }
        'copyCount'   { $display[56]=4 }
        'badStart'    { $display[12]=1 }
        'notZero'     { $display[16]=8 }
        'busyEngine'  { $engine[8]=1 }
        'errEngine'   { $engine[12]=1 }
        'archive'     { $engine[8]=15 }
        'staleBoot'   { Set-RecordStamp $engine 16 ($stamp-6000000000L) }
        'futureBoot'  { Set-RecordStamp $display 32 ($stamp+6000000000L) }
        'outOfOrder'  { Set-RecordStamp $engine 16 ($stamp+1) }
        'restorePrev' { $mock.Driver.Ps4GpuRecoverArm=55;$mock.Driver.Ps4GpuRequestArm=91;$mock.Driver.Ps4GpuRequestTime=$stamp }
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
            if (!$mock.Writes.Contains($Matches[2])) { throw "$label missed readback failure" }
        } elseif ($fault -in 'driverChanged','pairChanged','stageChanged','guardChanged','startChanged','resetChanged','flush1','replaceToken') {
            if (!$mock.Writes.Count -or $mock.Writes.Contains('Ps4GpuStage')) { throw "$label published a partial request" }
            if ($fault -eq 'replaceToken' -and $mock.Driver.Ps4GpuStageArm -ne 712) { throw "$label changed a newer owner" }
            if ($fault -eq 'pairChanged' -and $mock.Driver.Ps4GpuRequestArm -ne 12346) { throw "$label erased a foreign receipt" }
            if ($fault -in 'flush1','guardChanged','startChanged','resetChanged' -and
                ($mock.Driver.Ps4GpuStageArm -ne 91 -or $null -ne $mock.Driver.Ps4GpuRequestArm -or
                $null -ne $mock.Driver.Ps4GpuRequestTime)) { throw "$label incomplete rollback" }
        } elseif ($fault -eq 'afterCommit') {
            if ($mock.Driver.Ps4GpuStageArm -ne 876 -or $mock.Driver.Ps4GpuStage -ne 8) { throw "$label overwrote a changed commit" }
        } elseif ($fault -in 'flush2','restorePrev') {
            if ($mock.Driver.Ps4GpuStageArm -ne 91 -or $mock.Driver.Ps4GpuStage -ne 0) { throw "$label incomplete disarm" }
            if ($fault -eq 'restorePrev' -and ($mock.Driver.Ps4GpuRecoverArm -ne 55 -or $mock.Driver.Ps4GpuRequestTime -ne $stamp -or $mock.Driver.Ps4GpuRequestArm -ne 91)) { throw "$label lost prior receipt" }
        } elseif ($fault -eq 'disarmFailed') {
            if ($mock.Driver.Ps4GpuStage -ne 0 -or !$mock.Removed.Count) { throw "$label did not attempt recovery" }
        } elseif ($mock.Writes.Count -or $mock.Removed.Count) { throw "$label unexpected registry changes" }
    } elseif ($stage -eq 0) {
        $restore=([Environment]::Is64BitProcess -and $ids -eq '9924' -and $version -in '1.1.0.8','1.1.0.9','1.1.0.10','1.1.0.11' -and $fault -notin 'partial','missingState')
        if (($mock.Router.DwmForceCpu -eq 1) -ne $restore) { throw "$label incorrect desktop recovery" }
        $matched=$fault -in '','stageOnly','stale','failedPnp'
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
    if ($should -and $mock.Flush -lt 2) { throw "$label missing durable publication" }
    $script:checks++
}

Test-StagePlan '9924' 5 $false '1.1.0.11' -fault 'diagnostic'
foreach ($fault in 'resetNow','resetType','resetZero','resetFuture') {
    foreach ($level in 1,7,8) { Test-StagePlan '9924' $level $false '1.1.0.11' -fault $fault }
}
foreach ($fault in 'noDisplay','noEngine','badDisplay','badEngine','short','notBinary','wrongPci','wrongEngine','pending','badPitch',
    'copyCount','badStart','notZero','busyEngine','errEngine','staleBoot','futureBoot','outOfOrder','resetChanged','startChanged',
    'flush1','flush2','restorePrev','replaceToken','afterCommit') {
    Test-StagePlan '9924' 8 $false '1.1.0.11' -fault $fault
}
Test-StagePlan '9924' 8 $true '1.1.0.11' -fault 'resetOld'
Test-StagePlan '9924' 8 $true '1.1.0.11' -fault 'archive'
foreach ($id in '9920','9922','9923') {
    Test-StagePlan $id 0 (!$ProKit)
    Test-StagePlan $id 8 (!$ProKit)
    Test-StagePlan $id 8 $false '1.1.0.11'
    Test-StagePlan $id 0 $false '1.0.17.0'
    Test-StagePlan $id 8 $false '1.0.17.0'
    if (!$ProKit) {
        foreach ($minor in 2..15) {
            Test-StagePlan $id 8 $false "1.0.$minor.0"
            Test-StagePlan $id 0 ($minor -gt 2 -or $id -eq '9923') "1.0.$minor.0"
        }
    }
}
foreach ($minor in 0..10) {
    Test-StagePlan '9924' 8 $false "1.1.0.$minor"
    Test-StagePlan '9924' 0 $true "1.1.0.$minor"
}
Test-StagePlan '9924' 8 $false '1.1.0.11' -fault 'failedPnp'
Test-StagePlan '9924' 0 $true '1.1.0.8' -fault 'failedPnp'
Test-StagePlan '9924' 0 $false '1.0.16.0'
Test-StagePlan '9920' 0 $false '1.1.0.8'
Test-StagePlan '9924' 0 $false '1.1.0.12'
Test-StagePlan '9924' 8 $false '1.1.0.12'
Test-StagePlan '9923' 0 (!$ProKit) '1.0.2.1'
Test-StagePlan '9924' 1 $false '1.1.0.4'
Test-StagePlan '9924' 8 $false '1.1.0.5'
Test-StagePlan '9924' 0 $true '1.1.0.5'
Test-StagePlan '9924' 8 $false '1.0.16.0'
Test-StagePlan '9924' 8 $false '1.0.0.10' 'ps4dod'
Test-StagePlan '9924' 0 $false '1.0.0.10' 'ps4dod'
Test-StagePlan @('9920','9924') 8 $false '1.1.0.11'
Test-StagePlan @('9920','9923') 8 $false
Test-StagePlan '9921' 8 $false
Test-StagePlan '99230' 8 $false
Test-StagePlan '9922' 8 $false '1.0.16.0' 'ps4dod'
foreach ($level in 0..8) { Test-StagePlan '9924' $level $true '1.1.0.11' }
foreach ($fault in 'busy','badKey','repeat','diagnostic','stageType','stageAbsent','missingState','badActive','switch',
        'wrongSchema','schemaType','countAbsent','countType','unconfirmed','fullArm','trying','tryingArm','handled',
        'zeroToken','sameToken','driverChanged','pairChanged','stageChanged','guardChanged') {
    Test-StagePlan '9924' 8 $false '1.1.0.11' -fault $fault
}
foreach ($name in 'Ps4GpuStageArm','Ps4GpuRequestTime','Ps4GpuRequestArm','Ps4GpuStage') {
    Test-StagePlan '9924' 8 $false '1.1.0.11' -fault "type-$name"
    Test-StagePlan '9924' 8 $false '1.1.0.11' -fault "value-$name"
}
Test-StagePlan '9924' 7 $false '1.1.0.11' -fault 'handled'
Test-StagePlan '9924' 0 $true '1.1.0.4' -fault 'missingState'
Test-StagePlan '9924' 0 $false '1.1.0.4' -fault 'disarmFailed'
foreach ($fault in 'partial','foreign','badLevel','stringLevel','negative','stageOnly','stale','badActive','switch','wrongSchema') {
    Test-StagePlan '9924' 0 $true '1.1.0.11' -fault $fault
}
Test-StagePlan '9924' 8 $true '1.1.0.11' -fault 'stale'
Test-StagePlan '9924' 8 $false '1.1.0.11' -fault 'install'
Write-Output "PASS $checks simulated stage changes and refusals"
