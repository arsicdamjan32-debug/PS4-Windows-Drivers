#requires -Version 5.1
<#
Read-only recovery evidence collector for a boot that froze before the panel opened.
Run from the source directory in ordinary Windows or Safe Mode before removing the
display driver. No driver, GPU, boot setting, registry value or trust setting changes.
Windows PowerShell 5.1 is sufficient. The report contains allowlisted summaries,
not raw registry/event exports, memory dumps, command lines or device serial numbers.
#>
[CmdletBinding()]
param([string] $OutputFile, [switch] $FunctionsOnly)

function Get-LiverpoolReceiptPci([string] $Name, $Value) {
    $types = @{
        Ps4DisplayStart = @(72, 0x50533401)
        Ps4EngineStart = @(24, 0x50534701)
        Ps4GpuHandoff = @(64, 0x50534801)
        Ps4GpuLastAttempt = @(24, 0x50535201)
    }
    if (-not $types.ContainsKey($Name) -or $Value -isnot [byte[]]) { return '' }
    $kind = $types[$Name]
    if ($Value.Length -ne $kind[0] -or [BitConverter]::ToUInt32($Value, 0) -ne $kind[1]) { return '' }
    $pci = [BitConverter]::ToUInt32($Value, 4)
    if (($pci -band 65535) -ne 0x1002) { return '' }
    $id = '{0:X4}' -f ($pci -shr 16)
    if ($id -notin @('9920', '9922', '9923', '9924')) { return '' }
    return $id
}
function Get-LiverpoolPciId([System.Collections.IDictionary] $Values) {
    $matching = $Values['MatchingDeviceId']
    if ($null -ne $matching) {
        $pattern = '^PCI' + [Regex]::Escape([string] [char] 92) + 'VEN_1002&DEV_(9920|9922|9923|9924)(?:&[A-Za-z0-9_&]+)?$'
        if ($matching -is [string] -and $matching -match $pattern) { return $Matches[1] }
        return ''
    }
    # Older class keys can survive rollback without a present PCI node.
    $identity = ''
    foreach ($name in @('Ps4DisplayStart', 'Ps4EngineStart', 'Ps4GpuHandoff')) {
        $candidate = Get-LiverpoolReceiptPci $name $Values[$name]
        if ($candidate -eq '') { continue }
        if ($identity -ne '' -and $candidate -ne $identity) { return '' }
        $identity = $candidate
    }
    return $identity
}
function ConvertTo-LiverpoolFileTime($Value) {
    if ($Value -isnot [long] -or $Value -le 0) { return 'invalid timestamp' }
    try { return [DateTime]::FromFileTimeUtc($Value).ToString('u', [Globalization.CultureInfo]::InvariantCulture) }
    catch { return 'invalid timestamp' }
}
function ConvertTo-LiverpoolReceiptSummary([string] $Name, $Value) {
    if ($Name -notin @('Ps4DisplayStart', 'Ps4EngineStart', 'Ps4GpuHandoff', 'Ps4GpuLastAttempt')) { return '' }
    $pci = Get-LiverpoolReceiptPci $Name $Value
    if ($pci -eq '') { return $Name + ' invalid record' }
    $prefix = $Name + ' PCI 1002:' + $pci + ' / '
    $a = [BitConverter]::ToUInt32($Value, 8)
    $b = [BitConverter]::ToUInt32($Value, 12)
    switch ($Name) {
        Ps4EngineStart {
            $steps = @('No engine test', 'Display, memory and firmware', 'GART', 'Interrupts', 'GFX ring', 'SDMA',
                'GPU virtual memory', 'Paging', 'Full WDDM startup', 'Stage 8 request', 'BAR5 mapping',
                'Display timing', 'Stage request read or validation', 'MSI interrupt assignment',
                'POST framebuffer and scanout', 'Stage 0 recovery archive')
            $step = 'unknown step ' + $a
            if ($a -lt $steps.Length) { $step = $steps[$a] }
            return $prefix + $step + (' / status 0x{0:X8} / ' -f $b) + (ConvertTo-LiverpoolFileTime ([BitConverter]::ToInt64($Value, 16)))
        }
        Ps4DisplayStart {
            $stage = [BitConverter]::ToUInt32($Value, 16)
            $phase = 'unknown state ' + $a
            $states = @('', 'starting', 'awaiting confirmation', 'desktop confirmed', 'start failed', 'stopped', 'confirmation failed')
            if ($a -gt 0 -and $a -lt $states.Length) { $phase = $states[$a] }
            return $prefix + $phase + ' / stage ' + $stage + (' / status 0x{0:X8} / ' -f $b) +
                [BitConverter]::ToUInt32($Value, 20) + 'x' + [BitConverter]::ToUInt32($Value, 24) +
                ' / pitch ' + [BitConverter]::ToUInt32($Value, 28) + ' / ' + (ConvertTo-LiverpoolFileTime ([BitConverter]::ToInt64($Value, 32)))
        }
        Ps4GpuHandoff {
            return $prefix + ('flags 0x{0:X8} / BAR bytes {1} / ' -f $a, $b) +
                'VRAM MiB ' + [BitConverter]::ToUInt32($Value, 16) + ' / totals ' +
                [BitConverter]::ToUInt32($Value, 20) + 'x' + [BitConverter]::ToUInt32($Value, 24) +
                ' / stride ' + [BitConverter]::ToUInt32($Value, 28) + (' / probe 0x{0:X8}' -f [BitConverter]::ToUInt32($Value, 32)) +
                ' / IRQ ' + [BitConverter]::ToUInt32($Value, 36) + ' / ' + (ConvertTo-LiverpoolFileTime ([BitConverter]::ToInt64($Value, 48))) +
                (' / StartDevice 0x{0:X8}' -f [BitConverter]::ToUInt32($Value, 60))
        }
        Ps4GpuLastAttempt {
            return $prefix + 'stage ' + ($a -band 255) + ' / handled ' + (($a -band 256) -ne 0) +
                ' / token ' + $b + ' / ' + (ConvertTo-LiverpoolFileTime ([BitConverter]::ToInt64($Value, 16)))
        }
    }
}
function Format-LiverpoolKnownValues([System.Collections.IDictionary] $Values) {
    foreach ($name in @('Ps4GpuStage', 'Ps4GpuStageArm', 'Ps4GpuRequestArm', 'Ps4GpuInstallArm', 'Ps4GpuRecoverArm',
        'Ps4GpuFullTableArm', 'Ps4GpuStageTrying', 'Ps4GpuStageTryingArm', 'UnconfirmedStarts', 'GladiusCopyOnce')) {
        $value = $Values[$name]
        if ($null -eq $value) { continue }
        if ($value -is [int]) { $name + ' ' + $value }
        else { $name + ' invalid type' }
    }
    foreach ($name in @('Ps4GpuRequestTime', 'Ps4GpuResetTime')) {
        if ($null -ne $Values[$name]) { $name + ' ' + (ConvertTo-LiverpoolFileTime $Values[$name]) }
    }
    foreach ($name in @('Ps4DisplayStart', 'Ps4EngineStart', 'Ps4GpuHandoff', 'Ps4GpuLastAttempt')) {
        if ($null -ne $Values[$name]) { ConvertTo-LiverpoolReceiptSummary $name $Values[$name] }
    }
}
function Format-LiverpoolClassSnapshots([object[]] $Snapshots) {
    $found = 0
    foreach ($snapshot in $Snapshots) {
        if ($snapshot.Class -notmatch '^[0-9]{4}$' -or $snapshot.Values -isnot [System.Collections.IDictionary]) { continue }
        $pci = Get-LiverpoolPciId $snapshot.Values
        if ($pci -eq '') { continue }
        $found++
        'Display class ' + $snapshot.Class + ' / PCI 1002:' + $pci + ' / historical entry, live state unverified'
        $version = $snapshot.Values['DriverVersion']
        if ($version -is [string] -and $version -match '^[0-9]{1,5}(\.[0-9]{1,5}){3}$') { 'DriverVersion ' + $version }
        $inf = $snapshot.Values['InfPath']
        if ($inf -is [string] -and $inf -match '^(ps4gpu|ps4dod|oem[0-9]{1,6})\.inf$') { 'InfPath ' + $inf }
        Format-LiverpoolKnownValues $snapshot.Values
        ''
    }
    if ($found -eq 0) { 'No retained PS4 display class receipts found. Rollback or driver removal may have removed them.' }
}
function Read-LiverpoolRegistryValues([Microsoft.Win32.RegistryKey] $Key) {
    $values = @{}
    foreach ($name in @('MatchingDeviceId', 'DriverVersion', 'InfPath', 'Ps4GpuStage', 'Ps4GpuStageArm',
        'Ps4GpuRequestArm', 'Ps4GpuInstallArm', 'Ps4GpuRecoverArm', 'Ps4GpuRequestTime', 'Ps4GpuResetTime',
        'Ps4DisplayStart', 'Ps4EngineStart', 'Ps4GpuHandoff', 'Ps4GpuFullTableArm', 'Ps4GpuStageTrying',
        'Ps4GpuStageTryingArm', 'UnconfirmedStarts', 'Ps4GpuLastAttempt', 'GladiusCopyOnce')) {
        $value = $Key.GetValue($name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        if ($null -ne $value) { $values[$name] = $value }
    }
    return ,$values
}
function Read-LiverpoolClassSnapshots {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}', $false)
    if ($null -eq $key) { return }
    try {
        $names = @($key.GetSubKeyNames() | Where-Object { $_ -match '^[0-9]{4}$' } | Sort-Object | Select-Object -First 256)
        foreach ($name in $names) {
            $entry = $key.OpenSubKey($name, $false)
            if ($null -eq $entry) { continue }
            try { @{ Class = $name; Values = (Read-LiverpoolRegistryValues $entry) } }
            finally { $entry.Dispose() }
        }
    } finally { $key.Dispose() }
}
function Format-LiverpoolGuardSnapshots([object[]] $Snapshots, $ActiveBefore, $ActiveAfter) {
    $valid = @($Snapshots | Where-Object {
        $_.Name -is [string] -and $_.Name -cmatch '^[0-9a-f]{32}$' -and
        [object]::Equals($_.Ready, 2) -and $_.Values -is [System.Collections.IDictionary]
    })
    $selected = @($valid | Where-Object { $_.Name -ceq $ActiveBefore } | Select-Object -First 1)
    $remaining = 16 - $selected.Count
    $selected += @($valid | Where-Object { $_.Name -cne $ActiveBefore } | Sort-Object Name | Select-Object -First $remaining)
    if ($valid.Count -gt $selected.Count) { 'Additional historical generations omitted after the 16-entry limit.' }
    $index = 0
    foreach ($snapshot in $selected) {
        $index++
        'Shared guard generation ' + $index + ' / ' + $(if ($snapshot.Name -ceq $ActiveBefore) { 'selected at snapshot start' } else { 'historical' })
        Format-LiverpoolKnownValues $snapshot.Values
    }
    if (-not [object]::Equals($ActiveBefore, $ActiveAfter)) { 'Generation selection changed during capture. Treat this as historical evidence and collect again while idle.' }
}
function Read-LiverpoolGuardSnapshots {
    $state = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\ps4gpu\SharedState\StateV2', $false)
    if ($null -eq $state) { return 'Shared startup guard unavailable.' }
    try {
        $active = $state.GetValue('Active')
        $generations = $state.OpenSubKey('Generations', $false)
        if ($null -eq $generations) { return 'Shared startup generations unavailable.' }
        try {
            $names = @($generations.GetSubKeyNames() | Where-Object { $_ -match '^[0-9a-f]{32}$' })
            $selected = @()
            if ($active -is [string] -and $active -cmatch '^[0-9a-f]{32}$' -and $names -ccontains $active) { $selected += $active }
            $selected += @($names | Where-Object { $_ -cne $active } | Sort-Object | Select-Object -First 15)
            if ($names.Count -gt $selected.Count) { 'Additional historical generations omitted after the 16-entry limit.' }
            $snapshots = @()
            foreach ($name in $selected) {
                $generation = $generations.OpenSubKey($name, $false)
                if ($null -eq $generation) { continue }
                try {
                    if (-not [object]::Equals($generation.GetValue('Ready'), 2)) { continue }
                    $data = $generation.OpenSubKey('Data', $false)
                    if ($null -eq $data) { continue }
                    try {
                        $snapshots += @{ Name = $name; Ready = 2; Values = (Read-LiverpoolRegistryValues $data) }
                    } finally { $data.Dispose() }
                } finally { $generation.Dispose() }
            }
            Format-LiverpoolGuardSnapshots $snapshots $active ($state.GetValue('Active'))
        } finally { $generations.Dispose() }
    } finally { $state.Dispose() }
}
function Read-LiverpoolSystemEvents([DateTime] $EndTime = [DateTime]::Now) {
    # Event metadata is enough to correlate a recovery or forced shutdown.
    # Do not export localized messages, insertion strings or raw event XML.
    # Provider/ID pairs follow Microsoft's shutdown and reboot event guide.
    # https://learn.microsoft.com/troubleshoot/windows-server/performance/troubleshoot-unexpected-reboots-system-event-logs
    # https://learn.microsoft.com/powershell/module/microsoft.powershell.diagnostics/get-winevent?view=powershell-5.1
    $end = $EndTime.ToUniversalTime()
    $start = $end.AddDays(-7)
    $timeFormat = 'yyyy-MM-dd HH:mm:ss.fff'
    $records = New-Object 'System.Collections.Generic.List[object]'
    $status = New-Object 'System.Collections.Generic.List[string]'
    $filters = @(
        @{ ProviderName = 'Display'; Id = @(4101) },
        @{ ProviderName = 'Microsoft-Windows-WER-SystemErrorReporting'; Id = @(1001) },
        @{ ProviderName = 'Microsoft-Windows-Kernel-Power'; Id = @(41) },
        @{ ProviderName = 'Microsoft-Windows-WHEA-Logger'; Id = @(1, 17, 18, 19, 20, 46, 47) },
        @{ ProviderName = 'User32'; Id = @(1074) },
        @{ ProviderName = 'Microsoft-Windows-Kernel-General'; Id = @(12, 13) },
        @{ ProviderName = 'EventLog'; Id = @(6005, 6006, 6008, 6009) }
    )
    'System event timeline / UTC / newest 16 per provider / oldest first'
    'Window ' + $start.ToString($timeFormat, [Globalization.CultureInfo]::InvariantCulture) + 'Z through ' +
        $end.ToString($timeFormat, [Globalization.CultureInfo]::InvariantCulture) + 'Z'
    'Times show when Windows logged each event. Events 41 and 6008 can be logged at the next startup.'
    'Shutdown events describe Windows progress and do not establish that the console physically powered off.'
    foreach ($filter in $filters) {
        $provider = $filter.ProviderName
        $filter.LogName = 'System'
        $filter.StartTime = $start
        $filter.EndTime = $end
        $seen = $invalid = 0
        $failed = $false
        try {
            # Process each record immediately so a later reader failure cannot
            # discard already captured metadata or leave its handles open.
            Get-WinEvent -FilterHashtable $filter -MaxEvents 16 -ErrorAction Stop | ForEach-Object {
                $event = $_
                try {
                    $seen++
                    if ($seen -gt 16) { return }
                    $time = $event.TimeCreated
                    $id = $event.Id
                    if ($event.ProviderName -ne $provider -or $id -isnot [int] -or $id -notin $filter.Id -or
                        $time -isnot [DateTime]) { $invalid++; return }
                    $utc = $time.ToUniversalTime()
                    if ($utc -lt $start -or $utc -gt $end) { $invalid++; return }
                    $record = $event.RecordId
                    $recordText = 'unavailable'
                    $sortRecord = 0L
                    if (($record -is [long] -or $record -is [int]) -and $record -ge 0) {
                        $sortRecord = [long] $record
                        $recordText = $sortRecord.ToString([Globalization.CultureInfo]::InvariantCulture)
                    }
                    $records.Add([pscustomobject] @{
                        TimeCreated = $utc
                        RecordId = $sortRecord
                        Text = $provider + ' / event ' + $id + ' / ' +
                            $utc.ToString($timeFormat, [Globalization.CultureInfo]::InvariantCulture) + 'Z / record ' + $recordText
                    })
                } catch { $invalid++ }
                finally { if ($event -is [IDisposable]) { $event.Dispose() } }
            }
        } catch {
            $failed = $true
            if ($_.FullyQualifiedErrorId -like 'NoMatchingEventsFound*') {
                $status.Add($provider + ' / no matching events in the last seven days')
            } else {
                $status.Add($provider + ' / event query unavailable')
            }
        }
        if (-not $failed -and $seen -eq 0) {
            $status.Add($provider + ' / no matching events in the last seven days')
        }
        if ($invalid) { $status.Add($provider + ' / skipped invalid event metadata ' + $invalid) }
    }
    foreach ($record in ($records | Sort-Object TimeCreated, RecordId)) { $record.Text }
    $status
}
if ($FunctionsOnly) { return }
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($OutputFile)) {
    $OutputFile = Join-Path (Get-Location).Path ('Liverpool-startup-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '.txt')
}
$lines = New-Object 'System.Collections.Generic.List[string]'
$lines.Add('Liverpool read-only startup evidence / format 1 / ' + [DateTime]::UtcNow.ToString('u'))
$lines.Add('Historical receipts do not confirm that the current driver loaded or that GPU rendering works.')
$lines.Add('A hard freeze can leave no bugcheck or dump. Kernel-Power 41 records an unclean shutdown and does not identify its cause.')
$lines.Add('No registry, driver, boot policy, trust or GPU settings were changed. Existing reports are never overwritten.')
$lines.Add('')
try { foreach ($line in (Format-LiverpoolClassSnapshots @(Read-LiverpoolClassSnapshots))) { $lines.Add($line) } }
catch { $lines.Add('Display class registry evidence unavailable. Try an elevated Windows PowerShell session in Safe Mode.') }
try { foreach ($line in (Read-LiverpoolGuardSnapshots)) { $lines.Add($line) } }
catch { $lines.Add('Shared startup guard evidence unavailable.') }
$lines.Add('')
try { foreach ($line in (Read-LiverpoolSystemEvents)) { $lines.Add($line) } }
catch { $lines.Add('System event metadata unavailable. Event Log may be absent in this Windows image or Safe Mode session.') }
$file = [IO.File]::Open([IO.Path]::GetFullPath($OutputFile), [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
try {
    $writer = New-Object IO.StreamWriter($file, (New-Object Text.UTF8Encoding($false)))
    try { foreach ($line in $lines) { $writer.WriteLine($line) } }
    finally { $writer.Dispose() }
} finally { $file.Dispose() }
Write-Output ('Saved startup evidence to ' + [IO.Path]::GetFullPath($OutputFile))
