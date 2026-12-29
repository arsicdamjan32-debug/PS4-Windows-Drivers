# Set the ps4gpu bring-up level (Ps4GpuStage) on the PS4's Windows.  Run as Administrator
# (set-stage.cmd N does that).  Logs to set-stage.log next to this script.
#
#   0  stage 0: display only, no GPU register written (the state after every install)
#   1  map BAR5 read/write, verify the memory controller state (reads only)
#   2  + enable the GART (VMID 0)
#   3  + interrupt ring on the MSI
#   4  + RLC and CP microcode, GFX ring test, fence by interrupt
#   5  + SDMA microcode and ring tests
#   6  + VM contexts, an indirect buffer in VMID 1
#   7  + SDMA paging primitives
#   8  request full WDDM from Stage 0. Only the driver can arm a second start.
#
# Use Stage 0 for recovery. Never repeat an 8 or clear a failed start record.
param([Parameter(Mandatory)][ValidateRange(0, 8)][int]$Stage)

# BEGIN NATIVE
# Use the same uptime and durable-write checks as the panel. Keep the native
# declarations lazy so a missing compiler cannot prevent the Stage 0 disarm.
function Initialize-StageApi {
    if ('LiverpoolStageNative' -as [type]) { return }
    Add-Type -TypeDefinition @"
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
public static class LiverpoolStageNative {
    [DllImport("kernel32.dll")] public static extern ulong GetTickCount64();
    [DllImport("advapi32.dll", ExactSpelling=true)] public static extern int RegFlushKey(SafeRegistryHandle key);
}
"@
}
function Get-StageUptime {
    Initialize-StageApi
    return [LiverpoolStageNative]::GetTickCount64()
}
function Sync-StageKey($Path) {
    Initialize-StageApi
    $handle = Get-Item -LiteralPath $Path
    try {
        $result = [LiverpoolStageNative]::RegFlushKey($handle.Handle)
        if ($result -ne 0) { throw "Windows could not flush the driver state ($result). Save a report before restarting." }
    } finally { $handle.Dispose() }
}
# END NATIVE

function Assert-StageDesktop($Device, $Values) {
    $uptime = [long](Get-StageUptime)
    $now = [DateTime]::UtcNow.ToFileTimeUtc()
    $boot = $now - $uptime * 10000L
    $reset = $Values.Ps4GpuResetTime
    if ($null -ne $reset -and ($reset -isnot [long] -or $reset -le 0 -or $reset -ge $boot)) {
        throw 'Stage 0 reset is pending or invalid. Verify the reset and restart before testing.'
    }
    if ($Stage -ne 8) { return }
    if ($Device -notmatch '^PCI\\VEN_1002&DEV_(992[0234])(?:&|\\|$)') { throw 'Unrecognized PS4 display.' }
    $pci = [Convert]::ToUInt32(($Matches[1]+'1002'),16)
    $display = $Values.Ps4DisplayStart
    $engine = $Values.Ps4EngineStart
    # PS4_DISPLAY_START and PS4_ENGINE_START in native/ps4_start.h. Accept
    # idle Stage 0 or a completed Stage 0 recovery archive from this boot.
    if ($display -isnot [byte[]] -or $display.Length -ne 72 -or $engine -isnot [byte[]] -or $engine.Length -ne 24 -or
        [BitConverter]::ToUInt32($display,0) -ne 0x50533401 -or [BitConverter]::ToUInt32($display,4) -ne $pci -or
        [BitConverter]::ToUInt32($display,8) -ne 3 -or [BitConverter]::ToUInt32($display,12) -ne 0 -or
        [BitConverter]::ToUInt32($display,16) -ne 0 -or [BitConverter]::ToUInt64($display,56) -gt [BitConverter]::ToUInt64($display,48) -or
        [BitConverter]::ToUInt32($engine,0) -ne 0x50534701 -or [BitConverter]::ToUInt32($engine,4) -ne $pci -or
        [BitConverter]::ToUInt32($engine,8) -notin 0,15 -or [BitConverter]::ToUInt32($engine,12) -ne 0) {
        throw 'Stage 8 requires a confirmed Stage 0 desktop on this PS4. Check Startup details.'
    }
    $width = [BitConverter]::ToUInt32($display,20)
    $height = [BitConverter]::ToUInt32($display,24)
    $pitch = [BitConverter]::ToUInt32($display,28)
    $start = [BitConverter]::ToInt64($display,32)
    $idle = [BitConverter]::ToInt64($engine,16)
    if (!$width -or !$height -or $width -gt 4096 -or $height -gt 4096 -or $pitch -lt $width*4 -or $pitch -gt 65536 -or
        $idle -lt $boot -or $idle -gt $start -or $start -gt $now) {
        throw 'Invalid or stale Stage 0 record. Save a report before changing stages.'
    }
}

function Get-StageTarget {
    $found = @(Get-PnpDevice -PresentOnly -Class Display | Where-Object { $_.InstanceId -match '^PCI\\VEN_1002&DEV_992[0234](?:&|\\|$)' })
    if ($found.Count -ne 1) { throw 'Expected exactly one PS4 display adapter.' }
    $gpu = $found[0]
    $service = (Get-PnpDeviceProperty -InstanceId $gpu.InstanceId -KeyName DEVPKEY_Device_Service).Data
    if ($service -isnot [string] -or $service -ne 'ps4gpu') { throw 'This GPU requires the ps4gpu driver. Use Liverpool.exe first.' }
    $driver = (Get-PnpDeviceProperty -InstanceId $gpu.InstanceId -KeyName DEVPKEY_Device_Driver).Data
    if ($driver -isnot [string] -or $driver -notmatch '\A\{4d36e968-e325-11ce-bfc1-08002be10318\}\\[0-9]{4}\z') { throw 'Invalid display driver key.' }
    $path = "HKLM:\SYSTEM\CurrentControlSet\Control\Class\$driver"
    $values = Get-ItemProperty -LiteralPath $path
    $pro = $gpu.InstanceId -match 'DEV_9924(?:&|\\|$)'
    $expected = if ($pro) { '1.1.0.11' } else { '1.0.16.0' }
    # A failed start can still be disarmed. Scope that exception to known
    # PS4 renderers and keep the Slim-only 1.0.2 series on its own PCI ID.
    if ($Stage -eq 0) {
        $version = $values.DriverVersion
        $known = if ($pro) { $version -match '\A1\.1\.0\.([0-9]|1[01])\z' } else {
            $version -match '\A1\.0\.([3-9]|1[0-6])\.0\z' -or
                ($gpu.InstanceId -match 'DEV_9923(?:&|\\|$)' -and $version -in '1.0.2.0','1.0.2.1')
        }
        if ($version -isnot [string] -or !$known) { throw 'Unknown driver for this PS4. Check Device Manager and save a report.' }
    } else {
        if ($gpu.Status -ne 'OK') { throw 'Display driver has not started. Save a report and use Stage 0 for recovery.' }
        if (-not [object]::Equals($values.DriverVersion, $expected)) { throw "Install the matching $expected driver first." }
        $level = $values.Ps4GpuStage
        if ($level -isnot [int] -or $level -ne 0) {
            throw 'Return to Stage 0 and restart before another test.'
        }
        Assert-StageDesktop $gpu.InstanceId $values
    }
    return [pscustomobject]@{ Instance=$gpu.InstanceId; Key=$path; Values=$values }
}

function Get-ClearGeneration {
    $active = (Get-ItemProperty -LiteralPath $state -Name Active).Active
    if ($active -isnot [string] -or $active -cnotmatch '\A[0-9a-f]{32}\z') { throw 'Invalid active driver generation.' }
    $path = "$state\Generations\$active"
    $ready = (Get-ItemProperty -LiteralPath $path -Name Ready).Ready
    if (-not [object]::Equals($ready, 2)) { throw 'The active driver generation is unavailable.' }
    $data = Get-Item -LiteralPath "$path\Data"
    try {
        if (-not [object]::Equals($data.GetValue('UnconfirmedStarts'), 0) -or
            ($data.GetValueNames() -match '^(Ps4GpuFullTableArm|Ps4GpuStageTrying|Ps4GpuStageTryingArm)$')) {
            throw 'Driver startup is unconfirmed or guarded. Save a report and use Stage 0 for recovery.'
        }
    } finally { $data.Dispose() }
    if (-not [object]::Equals((Get-ItemProperty -LiteralPath $state -Name Active).Active, $active)) {
        throw 'The active driver generation changed.'
    }
    return $active
}

# A reset can nominate one existing, complete record. The kernel checks
# it again after a confirmed Stage 0 desktop. This script never erases it.
function Get-RecoveryArm {
    $token = $target.Values.Ps4GpuStageArm
    if ($token -isnot [int] -or $token -le 0 -or !(Test-Path -LiteralPath $state)) { return }
    $active = (Get-ItemProperty -LiteralPath $state -Name Active).Active
    if ($active -isnot [string] -or $active -cnotmatch '\A[0-9a-f]{32}\z') { return }
    $path = "$state\Generations\$active"
    if (-not [object]::Equals((Get-ItemProperty -LiteralPath $path -Name Ready).Ready, 2)) { return }
    $data = Get-Item -LiteralPath "$path\Data"
    try {
        $level = $data.GetValue('Ps4GpuStageTrying')
        if ($level -isnot [int] -or ($level -band (-bnot 0x100)) -notin (1..8) -or
            -not [object]::Equals($data.GetValue('Ps4GpuStageTryingArm'), $token) -or
            $data.GetValueNames() -contains 'Ps4GpuFullTableArm') { return }
    } finally { $data.Dispose() }
    $current = Get-StageTarget
    if ($current.Instance -ne $target.Instance -or $current.Key -ne $key -or
        -not [object]::Equals($current.Values.DriverVersion,$target.Values.DriverVersion) -or
        -not [object]::Equals($current.Values.Ps4GpuStageArm,$token) -or
        -not [object]::Equals($current.Values.Ps4GpuStage,0) -or
        -not [object]::Equals((Get-ItemProperty -LiteralPath $state -Name Active).Active,$active)) { return }
    return $token
}

function Remove-RecoveryReceipt {
    if ($null -ne $target.Values.Ps4GpuRecoverArm) {
        Remove-ItemProperty -LiteralPath $key -Name Ps4GpuRecoverArm
        if ($null -ne (Get-ItemProperty -LiteralPath $key).Ps4GpuRecoverArm) { throw 'Cannot remove the prior Stage 0 receipt.' }
    }
}

function Set-StageValue($Name, $Value) {
    $type = if ($Value -is [long]) { 'QWord' } else { 'DWord' }
    Set-ItemProperty -LiteralPath $key -Name $Name -Type $type -Value $Value
    # Registry DWORD and QWORD read back as Int32 and Int64. Reject coercion.
    if (-not [object]::Equals((Get-ItemProperty -LiteralPath $key -Name $Name).$Name, $Value)) {
        throw "Could not verify $Name. Check Stage 0 before restarting."
    }
}

# Reverse only this request, and preserve a later writer's values. The device
# must still be bound to our driver. Restoring the original token comes last.
function Undo-StageRequest {
    if (!$touched.Count) { return }
    $current = Get-ItemProperty -LiteralPath $key
    if (-not [object]::Equals($current.DriverVersion, $target.Values.DriverVersion) -or
        -not [object]::Equals($current.Ps4GpuStageArm, $arm)) { throw 'Driver or stage owner changed. Save a report before restarting.' }
    if ($committing -and [object]::Equals($current.Ps4GpuStage,$Stage)) {
        Set-StageValue Ps4GpuStage 0
        Sync-StageKey $key
    }
    for ($i = $touched.Count - 1; $i -ge 0; --$i) {
        $name = $touched[$i]
        $current = Get-ItemProperty -LiteralPath $key
        if (-not [object]::Equals($current.Ps4GpuStage,0) -or -not [object]::Equals($current.Ps4GpuStageArm,$arm) -or
            -not [object]::Equals($current.DriverVersion, $target.Values.DriverVersion)) { throw 'Cannot verify ownership during rollback.' }
        if (-not [object]::Equals($current.$name, $next[$name]) -or [object]::Equals($previous[$name],$next[$name])) { continue }
        if ($null -eq $previous[$name]) {
            Remove-ItemProperty -LiteralPath $key -Name $name
            if ($null -ne (Get-ItemProperty -LiteralPath $key).$name) { throw 'Could not undo an incomplete request.' }
        } else { Set-StageValue $name $previous[$name] }
    }
    Sync-StageKey $key
}

Start-Transcript -Path (Join-Path $PSScriptRoot 'set-stage.log') -Force | Out-Null
$mutex = $null
$held = $false
try {
    $ErrorActionPreference = 'Stop'
    $mutex = [System.Threading.Mutex]::new($false, 'Global\LiverpoolPs4GpuStageRequest')
    try { $held = $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $held = $true; throw 'A previous stage change was interrupted. Save a report.' }
    if (-not $held) { throw 'Another stage change is in progress.' }
    $state = 'HKLM:\SYSTEM\CurrentControlSet\Services\ps4gpu\SharedState\StateV2'
    $target = Get-StageTarget
    $key = $target.Key
    $before = $target.Values.Ps4GpuStage
    if ($Stage -eq 0) {
        # Save the safe stage first. DriverEntry also checks the shared arm before reading the device key.
        Set-StageValue Ps4GpuStage 0
        # Disarm every generation even if the initial flush fails.
        $flushFailure=$null
        try { Sync-StageKey $key } catch { $flushFailure=$_ }
        if (Test-Path -LiteralPath "$state\Generations") {
            foreach ($generation in Get-ChildItem -LiteralPath "$state\Generations") {
                $path = "$($generation.PSPath)\Data"
                if (-not (Test-Path -LiteralPath $path)) { continue }
                $data = Get-Item -LiteralPath $path
                try {
                    if ($data.GetValueNames() -contains 'Ps4GpuFullTableArm') {
                        Remove-ItemProperty -LiteralPath $path -Name Ps4GpuFullTableArm
                        if ($data.GetValueNames() -contains 'Ps4GpuFullTableArm') { throw 'Could not disarm the full WDDM table.' }
                    }
                } finally { $data.Dispose() }
            }
        }
        Remove-RecoveryReceipt
        Set-StageValue Ps4GpuResetTime ([DateTime]::UtcNow.ToFileTimeUtc())
        $recover = Get-RecoveryArm
        if ($null -ne $recover) {
            Set-StageValue Ps4GpuRecoverArm $recover
            Write-Host 'Stage 0 recovery requested for one prior attempt. The driver must confirm the desktop first.'
        }
        Sync-StageKey $key
        if ($flushFailure) { throw $flushFailure }
        # Leave custom router policies alone. Only restore the Pro package's
        # CPU desktop after Stage 0 and its disarm have already been verified.
        if ([Environment]::Is64BitProcess -and $target.Instance -match 'DEV_9924(?:&|\\|$)' -and
            $target.Values.DriverVersion -in '1.1.0.8','1.1.0.9','1.1.0.10','1.1.0.11') {
            $router = 'HKLM:\SOFTWARE\amdgpu-wddm\DesktopRouter'
            if (Test-Path -LiteralPath $router) {
                $cfg = Get-ItemProperty -LiteralPath $router
                if ([object]::Equals($cfg.DwmForceCpu,0) -and [object]::Equals($cfg.RequireKmdSwitches,0) -and
                    [object]::Equals($cfg.DirectFlipFront,0) -and $null -eq $cfg.CpuUmdPath -and
                    $null -eq $cfg.HostedUmdPath -and $null -eq $cfg.HostedClients) {
                    $now = Get-StageTarget
                    if ($now.Instance -ne $target.Instance -or $now.Key -ne $key -or
                        $now.Values.DriverVersion -ne $target.Values.DriverVersion -or
                        -not [object]::Equals($now.Values.Ps4GpuStage,0)) { throw 'Device changed after disarm. Check desktop policy.' }
                    Set-ItemProperty -LiteralPath $router -Name DwmForceCpu -Type DWord -Value 1
                    if (-not [object]::Equals((Get-ItemProperty -LiteralPath $router).DwmForceCpu,1)) {
                        throw 'Stage 0 saved but CPU desktop recovery is unconfirmed.'
                    }
                    Sync-StageKey $router
                    Write-Host 'Restored the PS4 Pro CPU desktop setting.'
                }
            }
        }
    } else {
        $active = Get-ClearGeneration
        $arm = Get-Random -Minimum 1 -Maximum 0x7FFFFFFF
        if ($arm -isnot [int] -or $arm -le 0 -or $arm -eq $target.Values.Ps4GpuStageArm -or [object]::Equals($arm,$target.Values.Ps4GpuInstallArm)) { throw 'Could not generate a fresh request.' }
        $next = [ordered]@{ Ps4GpuStageArm=$arm }
        if ($Stage -eq 8) {
            $next.Ps4GpuRequestTime=[DateTime]::UtcNow.ToFileTimeUtc()
            $next.Ps4GpuRequestArm=$arm
        }
        $next.Ps4GpuRecoverArm=$null
        $previous=@{}
        foreach ($name in $next.Keys) {
            $value=$target.Values.$name
            if ($null -ne $value -and (($name -eq 'Ps4GpuRequestTime' -and $value -isnot [long]) -or
                ($name -ne 'Ps4GpuRequestTime' -and $value -isnot [int]))) { throw 'Unexpected previous request data type.' }
            $previous[$name]=$value
        }
        $touched=[System.Collections.Generic.List[string]]::new()
        $committing=$false
        try {
            foreach ($name in $next.Keys) {
                $snapshot=Get-ItemProperty -LiteralPath $key
                if (-not [object]::Equals($snapshot.$name,$previous[$name]) -or -not [object]::Equals($snapshot.Ps4GpuStage,0) -or
                    -not [object]::Equals($snapshot.DriverVersion,$target.Values.DriverVersion) -or
                    ($touched.Count -and -not [object]::Equals($snapshot.Ps4GpuStageArm,$arm))) { throw 'Request changed during setup.' }
                $touched.Add($name)
                if ($null -eq $next[$name]) { Remove-RecoveryReceipt }
                else { Set-StageValue $name $next[$name] }
            }
            Sync-StageKey $key
            # Recheck both records, the binding and the guard before publishing the stage last.
            $current=Get-StageTarget
            if ($current.Instance -ne $target.Instance -or $current.Key -ne $key -or
                (Get-ClearGeneration) -cne $active) { throw 'The device or guard changed during setup.' }
            foreach ($name in $next.Keys) {
                if (-not [object]::Equals($current.Values.$name,$next[$name])) { throw 'Request readback failed before commit.' }
            }
            $committing=$true
            Set-StageValue Ps4GpuStage $Stage
            Sync-StageKey $key
            $current=Get-ItemProperty -LiteralPath $key
            if (-not [object]::Equals($current.Ps4GpuStage,$Stage) -or
                -not [object]::Equals($current.DriverVersion,$target.Values.DriverVersion)) { throw 'Driver or stage changed at commit.' }
            foreach ($name in $next.Keys) {
                if (-not [object]::Equals($current.$name,$next[$name])) { throw 'Request changed at commit.' }
            }
        } catch {
            Undo-StageRequest
            throw
        }
    }
    Write-Host "Ps4GpuStage: $before -> $Stage   ($key)"
    Write-Host 'Restart to apply the request. Check Startup details in Liverpool.exe.'
    if ($Stage -eq 8) { Write-Host 'Wait for Stage 8 queued and desktop confirmation before the second restart.' }
} catch {
    Write-Host "FAILED: $_"
    exit 1
} finally {
    if ($held) { $mutex.ReleaseMutex() }
    if ($null -ne $mutex) { $mutex.Dispose() }
    Stop-Transcript | Out-Null
}
