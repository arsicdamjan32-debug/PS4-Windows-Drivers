# Test only. Everything that touches a device, registry or file is simulated.
param([string]$ProKit)
$ErrorActionPreference='Stop'
$text=Get-Content -Raw (Join-Path $PSScriptRoot '..\ps4gpu\set-stage.ps1')
if ($ProKit) { $text=Get-Content -Raw (Join-Path $ProKit 'ps4gpu/set-stage.ps1') }
[void][scriptblock]::Create($text)
$text=$text.Replace('exit 1','throw').Replace('Start-Transcript -Path (Join-Path $PSScriptRoot ''set-stage.log'') -Force | Out-Null','').Replace('Stop-Transcript | Out-Null','')
if ($text -match 'Transcript|\bexit\b') {throw 'Unexpected script shape'}
function Get-PnpDevice([switch]$PresentOnly,$Class){foreach($id in $ids){[pscustomobject]@{InstanceId="PCI\VEN_1002&DEV_$id&SUBSYS_12341002\1"}}}
function Get-PnpDeviceProperty($InstanceId,$KeyName){if($KeyName -eq 'DEVPKEY_Device_Service'){@{Data=$service}}else{@{Data='mock'}}}
function Test-Path($Path){return $true}
function Get-ItemProperty($Path,$Name,$ErrorAction){return @{DriverVersion=$version;Ps4GpuStage=0;Ps4GpuFullTableArm=1}}
function Set-ItemProperty($Path,$Name,$Type,$Value){$writes[$Name]=$Value}
function Get-ChildItem($Path){return @{PSPath='mock'}}
function Join-Path($Path,$ChildPath){return 'mock'}
function Remove-ItemProperty($Path,$Name,$ErrorAction){$writes['disarmed']=$true}
function Write-Host($message){}
function Test-StagePlan($ids,$stage,$should,$version='1.0.10.0',$service='ps4gpu'){
    $writes=@{};$ok=$true
    try{& ([scriptblock]::Create($text)) -Stage $stage}catch{$ok=$false}
    if($ok -ne $should){throw "Selection failed $ids stage $stage"}
    if(!$should -and $writes.Count){throw 'Unexpected simulated registry writes'}
    if($should -and ($writes.Ps4GpuStage -ne $stage -or !$writes.Ps4GpuStageArm -or [bool]$writes.disarmed -ne ($stage -lt 8))){throw 'Invalid stage writes'}
}
if ($ProKit) {
    foreach($id in '9920','9922','9923'){
        Test-StagePlan $id 0 $false
        Test-StagePlan $id 8 $false
        Test-StagePlan $id 8 $false '1.1.0.4'
    }
    Test-StagePlan @('9920','9924') 8 $false '1.1.0.4'
    Test-StagePlan '9924' 8 $false '1.0.0.8' 'ps4dod'
    Test-StagePlan '9924' 8 $false '1.0.10.0'
    Test-StagePlan '9924' 8 $true '1.1.0.4'
    Test-StagePlan '9924' 0 $true '1.1.0.4'
    Test-StagePlan '9924' 8 $false '1.1.0.3'
    Test-StagePlan '9924' 0 $true '1.1.0.3'
    Write-Output 'PASS 16 PS4 Pro-only stage checks'
    return
}
foreach($id in '9920','9922','9923'){Test-StagePlan $id 8 $true;Test-StagePlan $id 0 $true}
foreach($id in '9924','9921','99230'){Test-StagePlan $id 8 $false}
Test-StagePlan @('9920','9923') 8 $false
Test-StagePlan '9923' 8 $false '1.0.2.0'
Test-StagePlan '9923' 0 $true '1.0.2.0'
Test-StagePlan '9922' 8 $false '1.0.10.0' 'ps4dod'
Test-StagePlan @('9920','9924') 8 $false
foreach($id in '9920','9922','9923'){
    Test-StagePlan $id 8 $false '1.0.4.0'
    Test-StagePlan $id 0 $true '1.0.4.0'
    Test-StagePlan $id 8 $false '1.0.3.0'
    Test-StagePlan $id 0 $true '1.0.3.0'
}
Test-StagePlan '9924' 8 $true '1.1.0.4'
Test-StagePlan '9924' 0 $true '1.1.0.4'
Test-StagePlan '9924' 8 $false '1.0.0.8' 'ps4dod'
Test-StagePlan '9923' 8 $false '1.1.0.4'
Test-StagePlan '9922' 8 $false '1.0.5.0'
foreach($id in '9920','9922','9923'){
    Test-StagePlan $id 8 $false '1.0.6.0'
    Test-StagePlan $id 0 $true '1.0.6.0'
}
Test-StagePlan '9924' 8 $false '1.1.0.0'
Test-StagePlan '9924' 0 $true '1.1.0.0'
foreach($id in '9920','9922','9923'){
    Test-StagePlan $id 8 $false '1.0.7.0'
    Test-StagePlan $id 0 $true '1.0.7.0'
}
Test-StagePlan '9924' 8 $false '1.1.0.1'
Test-StagePlan '9924' 0 $true '1.1.0.1'
foreach($id in '9920','9922','9923'){
    Test-StagePlan $id 8 $false '1.0.8.0'
    Test-StagePlan $id 0 $true '1.0.8.0'
}
Test-StagePlan '9924' 8 $false '1.1.0.2'
Test-StagePlan '9924' 0 $true '1.1.0.2'
Test-StagePlan '9924' 8 $false '1.1.0.3'
Test-StagePlan '9924' 0 $true '1.1.0.3'
foreach($id in '9920','9922','9923'){
    Test-StagePlan $id 8 $false '1.0.9.0'
    Test-StagePlan $id 0 $true '1.0.9.0'
}
Write-Output 'PASS 63 simulated stage changes and refusals'
