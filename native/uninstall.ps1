# Request removal of the ps4gpu driver packages and service.
# Run as Administrator (uninstall.cmd does that).  Works in Safe Mode, which
# uses Basic Display: the way back from a black screen.
# Logs to uninstall.log next to this script.
$ErrorActionPreference = 'Stop'
Start-Transcript -Path (Join-Path $PSScriptRoot 'uninstall.log') -Force | Out-Null
try {
    $list = pnputil /enum-drivers | Out-String
    if ($LASTEXITCODE -ne 0) { throw "Driver enumeration failed (exit code $LASTEXITCODE). The service and startup records were kept." }
    # Validate the complete list before removing anything. Unknown or localized
    # output must not be mistaken for an empty list followed by service deletion.
    $published = [regex]::Matches($list, '(?im)^[ \t]*Published Name:[ \t]*(oem[0-9]+\.inf)[ \t]*\r?$')
    $publishedLabels = [regex]::Matches($list, '(?im)^[ \t]*Published Name:')
    $originalLabels = [regex]::Matches($list, '(?im)^[ \t]*Original Name:')
    if ($list -notmatch '(?im)^[ \t]*Microsoft PnP Utility[ \t]*\r?$' -or !$published.Count -or
        $published.Count -ne $publishedLabels.Count -or $published.Count -ne $originalLabels.Count) {
        throw 'Cannot verify the PnPUtil driver list. Its format may be localized. No package or service changes were made.'
    }
    $packages = @()
    $graphicsVerified = $false
    $seen = @{}
    for ($i = 0; $i -lt $published.Count; ++$i) {
        $end = if ($i+1 -lt $published.Count) { $published[$i+1].Index } else { $list.Length }
        $block = $list.Substring($published[$i].Index, $end-$published[$i].Index)
        $original = [regex]::Matches($block, '(?im)^[ \t]*Original Name:[ \t]*([^\r\n]+)[ \t]*\r?$')
        $name = $published[$i].Groups[1].Value
        if ($original.Count -ne 1 -or $seen.ContainsKey($name) -or $original[0].Groups[1].Value.Trim() -notmatch '\.inf$') {
            throw 'The driver list is incomplete or ambiguous. No package or service changes were made.'
        }
        $seen[$name] = $true
        $originalName = $original[0].Groups[1].Value.Trim()
        if ($originalName -match '^ps4(?:gpu|hda)\.inf$') { $packages += $name }
        if ($originalName -eq 'ps4gpu.inf') { $graphicsVerified = $true }
    }
    if (!$graphicsVerified) { throw 'No matching PS4 graphics driver package was verified. No package or service changes were made.' }
    foreach ($name in $packages) {
        Write-Host "removing $name"
        pnputil /delete-driver $name /uninstall /force
        if ($LASTEXITCODE -notin 0,3010) {
            throw "Driver package removal failed for $name (exit code $LASTEXITCODE). Further removals and explicit service cleanup were skipped. Save a report before continuing."
        }
    }
    # The service and, with it, the driver's persistent state (boot-loop guard count, state
    # generations).  While the driver image is still loaded this only marks the service for
    # deletion; it is gone after the next boot.  Install again only after that boot.
    sc.exe delete ps4gpu
    if ($LASTEXITCODE -notin 0,1060) { throw "Driver package removal was accepted, but service removal failed (exit code $LASTEXITCODE)." }
    Write-Host '---- display adapters ----'
    try {
        Get-PnpDevice -Class Display | Format-Table -AutoSize Status, FriendlyName, InstanceId | Out-String -Width 300 | Write-Host
    } catch { Write-Host "Display adapter summary unavailable. $_" }
    Write-Host 'Removal accepted. Restart Windows before reinstalling the driver.'
} catch {
    Write-Host "FAILED: $_"
    exit 1
} finally {
    Stop-Transcript | Out-Null
}
exit 0
