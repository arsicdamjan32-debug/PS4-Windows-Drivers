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
    if ($Stage -gt 0) {
        $expected = if ($gpu.InstanceId -match 'DEV_9924(?:&|\\|$)') { '1.1.0.8' } else { '1.0.13.0' }
        if (-not [object]::Equals($values.DriverVersion, $expected)) { throw "Install the matching $expected driver first." }
        $level = $values.Ps4GpuStage
        if ($level -isnot [int] -or $level -lt 0 -or $level -ge 8 -or ($Stage -eq 8 -and $level -ne 0)) {
            throw 'Return to Stage 0 and restart before another test.'
        }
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

Start-Transcript -Path (Join-Path $PSScriptRoot 'set-stage.log') -Force | Out-Null
$mutex = $null
$held = $false
try {
    $ErrorActionPreference = 'Stop'
    $mutex = [System.Threading.Mutex]::new($false, 'Global\LiverpoolPs4GpuStageRequest')
    try { $held = $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $held = $true }
    if (-not $held) { throw 'Another stage change is in progress.' }
    $state = 'HKLM:\SYSTEM\CurrentControlSet\Services\ps4gpu\SharedState\StateV2'
    $target = Get-StageTarget
    $key = $target.Key
    $before = $target.Values.Ps4GpuStage
    if ($Stage -eq 0) {
        # Save the safe stage first. DriverEntry also checks the shared arm before reading the device key.
        Set-StageValue Ps4GpuStage 0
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
        # Leave custom router policies alone. Only restore the Pro package's
        # CPU desktop after Stage 0 and its disarm have already been verified.
        if ([Environment]::Is64BitProcess -and $target.Instance -match 'DEV_9924(?:&|\\|$)' -and
            [object]::Equals($target.Values.DriverVersion,'1.1.0.8')) {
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
                    Write-Host 'Restored the PS4 Pro CPU desktop setting.'
                }
            }
        }
    } else {
        $active = Get-ClearGeneration
        $arm = Get-Random -Minimum 1 -Maximum 0x7FFFFFFF
        if ($arm -isnot [int] -or $arm -le 0 -or $arm -eq $target.Values.Ps4GpuStageArm -or [object]::Equals($arm,$target.Values.Ps4GpuInstallArm)) { throw 'Could not generate a fresh request.' }
        Remove-RecoveryReceipt
        Set-StageValue Ps4GpuStageArm $arm
        if ($Stage -eq 8) {
            $time = [DateTime]::UtcNow.ToFileTimeUtc()
            Set-StageValue Ps4GpuRequestTime $time
            Set-StageValue Ps4GpuRequestArm $arm
        }
        # Recheck the binding, guard and complete request before publishing the stage last.
        $current = Get-StageTarget
        $values = $current.Values
        if ($current.Instance -ne $target.Instance -or $current.Key -ne $key -or
            $values.Ps4GpuStage -ne $before -or -not [object]::Equals($values.Ps4GpuStageArm, $arm) -or
            ($Stage -eq 8 -and (-not [object]::Equals($values.Ps4GpuRequestTime, $time) -or
                               -not [object]::Equals($values.Ps4GpuRequestArm, $arm))) -or
            (Get-ClearGeneration) -cne $active) { throw 'The device, guard or stage request changed. Save a report before restarting.' }
        Set-StageValue Ps4GpuStage $Stage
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
