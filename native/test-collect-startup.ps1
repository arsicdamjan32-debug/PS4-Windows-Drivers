# Fixture-only checks. No registry, event log or driver access is performed.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'collect-startup.ps1') -FunctionsOnly
$script:checks = 0
function Assert-LiverpoolCollector($Condition, [string] $Name) {
    if (-not $Condition) { throw ('FAIL  ' + $Name) }
    $script:checks++
    Write-Output ('PASS  ' + $Name)
}
function New-LiverpoolReceipt([uint32] $Tag, [string] $Pci, [int] $Length) {
    $record = New-Object byte[] $Length
    [Array]::Copy([BitConverter]::GetBytes($Tag), 0, $record, 0, 4)
    if ($Pci) {
        $identity = [Convert]::ToUInt32($Pci, 16) * 65536L + 0x1002
        [Array]::Copy([BitConverter]::GetBytes([uint32] $identity), 0, $record, 4, 4)
    }
    return ,$record
}
$pro = New-LiverpoolReceipt 0x50534701 '9924' 24
[Array]::Copy([BitConverter]::GetBytes(4), 0, $pro, 8, 4)
[Array]::Copy([BitConverter]::GetBytes(259), 0, $pro, 12, 4)
[Array]::Copy([BitConverter]::GetBytes([DateTime]::UtcNow.AddMinutes(-2).ToFileTimeUtc()), 0, $pro, 16, 8)
Assert-LiverpoolCollector ((Get-LiverpoolPciId @{ MatchingDeviceId = 'PCI\VEN_1002&DEV_9924&REV_01' }) -eq '9924') 'Identify Pro class after driver rollback'
Assert-LiverpoolCollector ((Get-LiverpoolPciId @{ MatchingDeviceId = 'PCI\VEN_1002&DEV_9923' }) -eq '9923') 'Identify Slim independently'
Assert-LiverpoolCollector ((Get-LiverpoolPciId @{ MatchingDeviceId = 'PCI\VEN_10DE&DEV_1B80'; Ps4EngineStart = $pro }) -eq '') 'Reject unrelated GPU even with copied receipt'
Assert-LiverpoolCollector ((Get-LiverpoolPciId @{ Ps4EngineStart = $pro }) -eq '9924') 'Recover orphaned matching startup receipt'
$line = ConvertTo-LiverpoolReceiptSummary 'Ps4EngineStart' $pro
Assert-LiverpoolCollector ($line -match 'PCI 1002:9924' -and $line -match 'GFX ring' -and $line -match '0x00000103') 'Preserve incomplete GFX startup evidence'
Assert-LiverpoolCollector ((ConvertTo-LiverpoolReceiptSummary 'Ps4EngineStart' ([byte[]] (1, 2, 3))) -eq 'Ps4EngineStart invalid record') 'Reject truncated record'
Assert-LiverpoolCollector ((ConvertTo-LiverpoolReceiptSummary 'Ps4EngineStart' 'C:\Users\private\file') -eq 'Ps4EngineStart invalid record') 'Reject arbitrary string without exporting it'
$wrong = $pro.Clone(); $wrong[6] = 0xFF
Assert-LiverpoolCollector ((Get-LiverpoolPciId @{ Ps4EngineStart = $wrong }) -eq '') 'Reject unknown PCI identity'
$snapshot = @(
    @{ Class = '0001'; Values = @{ MatchingDeviceId = 'PCI\VEN_10DE&DEV_1B80'; DriverVersion = 'secret-user-string' } },
    @{ Class = '0002'; Values = @{ MatchingDeviceId = 'PCI\VEN_1002&DEV_9924'; DriverVersion = '1.1.0.9'; InfPath = 'oem7.inf'; Ps4EngineStart = $pro; UnknownSecret = 'secret' } },
    @{ Class = '0003'; Values = @{ MatchingDeviceId = 'PCI\VEN_1002&DEV_9923'; DriverVersion = '1.0.14.0'; InfPath = 'C:\private\oem8.inf' } }
)
$text = (Format-LiverpoolClassSnapshots $snapshot) -join [Environment]::NewLine
Assert-LiverpoolCollector ($text -match 'class 0002' -and $text -match 'class 0003' -and $text -notmatch 'class 0001') 'Keep multiple PS4 driver histories and omit PC GPU'
Assert-LiverpoolCollector ($text -match '1.1.0.9' -and $text -match 'oem7.inf' -and $text -notmatch 'private|secret') 'Export allowlisted metadata only'
$bad = @( @{ Class = 'C:\private'; Values = @{ Ps4EngineStart = $pro; DriverVersion = 'private'; InfPath = 'private' } } )
Assert-LiverpoolCollector (((Format-LiverpoolClassSnapshots $bad) -join [Environment]::NewLine) -notmatch 'private') 'Reject malformed class identity'
$archive = New-LiverpoolReceipt 0x50535201 '9924' 24
[Array]::Copy([BitConverter]::GetBytes(263), 0, $archive, 8, 4)
[Array]::Copy([BitConverter]::GetBytes(17), 0, $archive, 12, 4)
[Array]::Copy([BitConverter]::GetBytes([DateTime]::UtcNow.AddDays(-2).ToFileTimeUtc()), 0, $archive, 16, 8)
$older = ConvertTo-LiverpoolReceiptSummary 'Ps4GpuLastAttempt' $archive
Assert-LiverpoolCollector ($older -match 'stage 7' -and $older -match 'handled True') 'Preserve archived prior-session attempt'
$class = @{ Class = '0004'; Values = @{ Ps4EngineStart = $pro; Ps4GpuStage = 'private'; Ps4GpuStageArm = 17 } }
$text = (Format-LiverpoolClassSnapshots @($class)) -join [Environment]::NewLine
Assert-LiverpoolCollector ($text -match 'Ps4GpuStage invalid type' -and $text -notmatch 'private') 'Retain malformed guard evidence with redaction'
Assert-LiverpoolCollector ((ConvertTo-LiverpoolReceiptSummary 'UnknownSecret' 'private') -eq '') 'Ignore unknown record names'
$one = 'a' * 32
$two = 'b' * 32
$guards = @(
    @{ Name = $two; Ready = 2; Values = @{ Ps4GpuLastAttempt = $archive } },
    @{ Name = $one; Ready = 2; Values = @{ Ps4GpuStageTrying = 263; Ps4GpuStageTryingArm = 17 } },
    @{ Name = 'private'; Ready = 2; Values = @{ Ps4GpuLastAttempt = $archive } },
    @{ Name = 'c' * 32; Ready = 1; Values = @{ Ps4GpuStageTrying = 8 } }
)
$text = (Format-LiverpoolGuardSnapshots $guards $one $one) -join [Environment]::NewLine
Assert-LiverpoolCollector ($text -match 'selected at snapshot start' -and $text -match 'historical' -and $text -match 'Ps4GpuStageTrying 263' -and $text -match 'stage 7') 'Retain active and prior generation evidence'
Assert-LiverpoolCollector ($text -notmatch 'private|Ps4GpuStageTrying 8|[ab]{32}') 'Ignore incomplete generation and redact generation names'
$text = (Format-LiverpoolGuardSnapshots $guards $one $two) -join [Environment]::NewLine
Assert-LiverpoolCollector ($text -match 'selection changed') 'Warn on concurrent generation change without claiming live state'
Write-Output ('Collector checks passed  ' + $script:checks)
