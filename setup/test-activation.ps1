# Run after Build.cmd or pass a staged x64 Panel directory to -PanelDir.
[CmdletBinding()]
param([string]$PanelDir)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $PanelDir) { $PanelDir = Join-Path $root 'Panel' }
$build = Join-Path $root 'build'
$id = 'ActivationSmoke-' + [guid]::NewGuid().ToString('N')
$work = Join-Path $build $id
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$executable = Join-Path $work 'Smoke.exe'
$log = Join-Path $work 'activation.log'
$null = New-Item -ItemType Directory -Path $work
try {
    Copy-Item -LiteralPath (Join-Path $PanelDir 'LiverpoolGpu.dll') -Destination $work
    # Build isolated fixtures without modifying the release source. A simulated
    # shell toggles the existing tray check while the device remains offline.
    $fixtures = @{
        'PanelActivation.cs' = @('Liverpool.Graphics.Panel', $id)
        'Panel.cs'           = @('DisplayDevice(Device.Scan());', 'DisplayDevice(new Device());')
        'Tools.cs'           = @('FindWindow("Shell_TrayWnd",null)!=IntPtr.Zero', 'simulateExplorer')
    }
    $inputs = foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' -File) {
        if ($fixtures.ContainsKey($file.Name)) {
            $before, $after = $fixtures[$file.Name]
            $code = [IO.File]::ReadAllText($file.FullName)
            if (-not $code.Contains($before)) { throw "Update activation fixture for $($file.Name)" }
            $path = Join-Path $work $file.Name
            [IO.File]::WriteAllText($path, $code.Replace($before, $after))
            $path
        } else { $file.FullName }
    }
    & $compiler /nologo /target:winexe /platform:x64 /main:Dashboard /codepage:65001 /optimize+ `
        /reference:System.IO.Compression.dll /reference:System.Web.Extensions.dll `
        "/out:$executable" (Join-Path $PSScriptRoot 'ActivationSmoke.cs') @inputs
    if ($LASTEXITCODE -ne 0) { throw 'Activation smoke build failed' }
    foreach ($mode in '--tray','--setup','--no-shell') {
        $process = Start-Process -FilePath $executable -WorkingDirectory $work -ArgumentList $mode -WindowStyle Hidden -PassThru
        try {
            if (-not $process.WaitForExit(40000)) { $process.Kill(); $process.WaitForExit(); throw "Activation timeout for $mode" }
            if ($process.ExitCode -ne 0) { throw "Activation failure for $mode ($($process.ExitCode))" }
        } finally { $process.Dispose() }
    }
    if (@(Select-String -LiteralPath $log -Pattern '^PASS panel closed cleanly$').Count -ne 3) {
        throw 'Missing clean exit in one or more activation tests'
    }
} finally {
    if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log }
    # Only remove this run's unique build subdirectory.
    $expected = Join-Path (Resolve-Path -LiteralPath $build).Path $id
    $actual = (Resolve-Path -LiteralPath $work).Path
    if ($actual -eq $expected) { Remove-Item -LiteralPath $actual -Recurse -Force }
}
