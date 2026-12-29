# Fixture-only checks. The real event log, registry and driver are never accessed.
# Run with Windows PowerShell 5.1.
$ErrorActionPreference = 'Stop'
$script:checks = 0
$script:queries = @()
$script:events = @()
$script:mode = 'timeline'
$script:privacyReads = 0
$script:end = [DateTime]::SpecifyKind([DateTime] '2026-12-29T12:00:00', [DateTimeKind]::Utc)
class LiverpoolPowerEvent : System.IDisposable {
    [string] $ProviderName
    [object] $Id
    [object] $TimeCreated
    [object] $RecordId
    [int] $DisposeCount
    [void] Dispose() { $this.DisposeCount++ }
}
function Assert-LiverpoolPowerEvents($Condition, [string] $Name) {
    if (-not $Condition) { throw ('FAIL  ' + $Name) }
    $script:checks++
    Write-Output ('PASS  ' + $Name)
}
function New-LiverpoolPowerEvent([string] $Provider, $Id, $Time, $Record) {
    $event = [LiverpoolPowerEvent]::new()
    $event.ProviderName = $Provider
    $event.Id = $Id
    $event.TimeCreated = $Time
    $event.RecordId = $Record
    foreach ($name in @('Message', 'Properties', 'UserId', 'MachineName')) {
        $event | Add-Member -MemberType ScriptProperty -Name $name -Value {
            $script:privacyReads++
            throw 'PRIVATE event payload must not be read'
        }
    }
    $script:events += $event
    return $event
}
function Get-WinEvent {
    [CmdletBinding()]
    param([hashtable] $FilterHashtable, [long] $MaxEvents)
    $script:queries += @{ Filter = $FilterHashtable.Clone(); MaxEvents = $MaxEvents }
    $provider = $FilterHashtable.ProviderName
    if ($script:mode -eq 'missing') {
        Write-Error -Message 'PRIVATE event search detail' -ErrorId NoMatchingEventsFound -ErrorAction Stop
    }
    if ($script:mode -eq 'denied') { throw [UnauthorizedAccessException]::new('PRIVATE account and path') }
    if ($script:mode -eq 'partial') {
        if ($provider -eq 'Display') {
            New-LiverpoolPowerEvent 'Display' 4101 ($script:end.AddMinutes(-1)) 400
            throw 'PRIVATE event reader failure after a record'
        }
        return
    }
    if ($script:mode -eq 'overflow') {
        if ($provider -eq 'Display') {
            for ($i = 0; $i -lt 20; $i++) {
                New-LiverpoolPowerEvent 'Display' 4101 ($script:end.AddMinutes(-1 - $i)) (500 - $i)
            }
        }
        return
    }
    if ($script:mode -eq 'malformed') {
        if ($provider -eq 'Display') {
            New-LiverpoolPowerEvent 'PRIVATE provider' 4101 ($script:end.AddMinutes(-1)) 300
            New-LiverpoolPowerEvent 'Display' 9999 ($script:end.AddMinutes(-1)) 301
            New-LiverpoolPowerEvent 'Display' '4101' ($script:end.AddMinutes(-1)) 302
            New-LiverpoolPowerEvent 'Display' 4101 'PRIVATE timestamp' 303
            New-LiverpoolPowerEvent 'Display' 4101 $null 304
            New-LiverpoolPowerEvent 'Display' 4101 ($script:end.AddDays(-8)) 305
            New-LiverpoolPowerEvent 'Display' 4101 ($script:end.AddSeconds(1)) 306
            New-LiverpoolPowerEvent 'Display' 4101 ($script:end.AddMinutes(-1)) 'PRIVATE record'
            New-LiverpoolPowerEvent 'Display' 4101 ($script:end.AddDays(-7)) $null
            New-LiverpoolPowerEvent 'Display' 4101 $script:end 307
        }
        return
    }
    switch ($provider) {
        'Display' { New-LiverpoolPowerEvent $provider 4101 ($script:end.AddMinutes(-7)) 99 }
        'Microsoft-Windows-WER-SystemErrorReporting' { New-LiverpoolPowerEvent $provider 1001 ($script:end.AddMinutes(-1)) 108 }
        'Microsoft-Windows-Kernel-Power' { New-LiverpoolPowerEvent $provider 41 ($script:end.AddMinutes(-1)) 107 }
        'Microsoft-Windows-WHEA-Logger' { New-LiverpoolPowerEvent $provider 18 ($script:end.AddMinutes(-8)) 98 }
        'User32' { New-LiverpoolPowerEvent $provider 1074 ($script:end.AddMinutes(-6)) 100 }
        'Microsoft-Windows-Kernel-General' {
            New-LiverpoolPowerEvent $provider 12 ($script:end.AddMinutes(-2).AddMilliseconds(200)) 104
            New-LiverpoolPowerEvent $provider 13 ($script:end.AddMinutes(-5)) 101
        }
        'EventLog' {
            New-LiverpoolPowerEvent $provider 6008 ($script:end.AddMinutes(-1)) 106
            New-LiverpoolPowerEvent $provider 6005 ($script:end.AddMinutes(-2).AddMilliseconds(300)) 105
            New-LiverpoolPowerEvent $provider 6006 ($script:end.AddMinutes(-4)) 102
            New-LiverpoolPowerEvent $provider 6009 ($script:end.AddMinutes(-2).AddMilliseconds(100)) 103
        }
    }
}
. (Join-Path $PSScriptRoot 'collect-startup.ps1') -FunctionsOnly
Assert-LiverpoolPowerEvents ($script:queries.Count -eq 0) 'Importing collector functions performs no event query'
$lines = @(Read-LiverpoolSystemEvents -EndTime $script:end)
$text = $lines -join [Environment]::NewLine
Assert-LiverpoolPowerEvents ($text -match 'User32 / event 1074' -and
    $text -match 'Kernel-General / event 13' -and $text -match 'EventLog / event 6006' -and
    $text -match 'Kernel-General / event 12' -and $text -match 'EventLog / event 6008') 'Retain shutdown request, shutdown progress and next boot evidence'
$expected = @{
    'Display' = '4101'
    'Microsoft-Windows-WER-SystemErrorReporting' = '1001'
    'Microsoft-Windows-Kernel-Power' = '41'
    'Microsoft-Windows-WHEA-Logger' = '1,17,18,19,20,46,47'
    'User32' = '1074'
    'Microsoft-Windows-Kernel-General' = '12,13'
    'EventLog' = '6005,6006,6008,6009'
}
Assert-LiverpoolPowerEvents ($script:queries.Count -eq 7) 'Query only the seven relevant System providers'
foreach ($query in $script:queries) {
    $filter = $query.Filter
    Assert-LiverpoolPowerEvents ($expected.ContainsKey($filter.ProviderName) -and
        ($filter.Id -join ',') -eq $expected[$filter.ProviderName] -and $filter.LogName -ceq 'System' -and
        $query.MaxEvents -eq 16 -and $filter.StartTime -eq $script:end.AddDays(-7) -and
        $filter.EndTime -eq $script:end) ('Bound provider, IDs, count and shared time window for ' + $filter.ProviderName)
}
$rows = @($lines | Where-Object { $_ -match ' / event [0-9]+ / ' })
$records = @($rows | ForEach-Object { if ($_ -match ' / record ([0-9]+)$') { [long] $Matches[1] } })
Assert-LiverpoolPowerEvents (($records -join ',') -ceq '98,99,100,101,102,103,104,105,106,107,108') 'Order timeline by UTC creation time and numeric record ID'
Assert-LiverpoolPowerEvents ($text -match 'EventLog / event 6009 / 2026-12-29 11:58:00.100Z / record 103') 'Preserve subsecond timing when shutdown events share a displayed second'
Assert-LiverpoolPowerEvents ($text -match 'oldest first' -and $text -match 'newest 16 per provider' -and
    $text -match 'do not establish.*physically powered off' -and $text -match 'next startup') 'Explain bounded coverage and limits of power-off evidence'
Assert-LiverpoolPowerEvents ($script:privacyReads -eq 0 -and $text -notmatch 'PRIVATE') 'Never read or export event payloads, accounts or machine names'
Assert-LiverpoolPowerEvents (@($script:events | Where-Object { $_.DisposeCount -ne 1 }).Count -eq 0) 'Dispose each returned event after copying metadata'

$script:mode = 'malformed'
$script:events = @()
$lines = @(Read-LiverpoolSystemEvents -EndTime $script:end)
$text = $lines -join [Environment]::NewLine
$rows = @($lines | Where-Object { $_ -match ' / event [0-9]+ / ' })
Assert-LiverpoolPowerEvents ($rows.Count -eq 3 -and $text -notmatch 'PRIVATE|event 9999|record 30[0-6]') 'Reject wrong providers, event IDs, timestamps and out-of-window records'
Assert-LiverpoolPowerEvents (@($rows | Where-Object { $_ -match 'record unavailable$' }).Count -eq 2 -and
    @($rows | Where-Object { $_ -match 'record 307$' }).Count -eq 1) 'Keep useful timestamps when record ID is absent or invalid'
Assert-LiverpoolPowerEvents (@($script:events | Where-Object { $_.DisposeCount -ne 1 }).Count -eq 0) 'Dispose rejected records as well as retained records'

$script:mode = 'overflow'
$script:events = @()
$lines = @(Read-LiverpoolSystemEvents -EndTime $script:end)
$rows = @($lines | Where-Object { $_ -match ' / event [0-9]+ / ' })
Assert-LiverpoolPowerEvents ($rows.Count -eq 16 -and ($rows -join ' ') -notmatch 'record 48[1-4]') 'Enforce the report cap when a reader returns excess events'
Assert-LiverpoolPowerEvents ($script:events.Count -eq 20 -and
    @($script:events | Where-Object { $_.DisposeCount -ne 1 }).Count -eq 0) 'Dispose events omitted by the report cap'

foreach ($mode in @('missing', 'denied', 'partial')) {
    $script:mode = $mode
    $script:events = @()
    $lines = @(Read-LiverpoolSystemEvents -EndTime $script:end)
    $text = $lines -join [Environment]::NewLine
    if ($mode -eq 'missing') {
        Assert-LiverpoolPowerEvents (@($lines | Where-Object { $_ -match 'no matching events' }).Count -eq 7) 'Report empty event queries without claiming shutdown success'
    } elseif ($mode -eq 'denied') {
        Assert-LiverpoolPowerEvents (@($lines | Where-Object { $_ -match 'event query unavailable' }).Count -eq 7) 'Continue when Event Log access is denied or unavailable'
    } else {
        Assert-LiverpoolPowerEvents ($text -match 'Display / event 4101' -and $text -match 'Display / event query unavailable' -and
            $script:events.Count -eq 1 -and $script:events[0].DisposeCount -eq 1) 'Retain and dispose records delivered before a query failure'
    }
    Assert-LiverpoolPowerEvents ($text -notmatch 'PRIVATE' -and $script:privacyReads -eq 0) ('Redact event error details for ' + $mode)
}
Write-Output ('Power event collector checks passed  ' + $script:checks)
