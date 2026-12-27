# Exercise the embedded signing plan with in-memory substitutes. No certificate or driver changes.
$ErrorActionPreference = 'Stop'
$text = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '..\src\Sign.ps1')
$tokens = $null
$errors = $null
[void][System.Management.Automation.Language.Parser]::ParseInput($text,[ref]$tokens,[ref]$errors)
if($errors.Count) { throw $errors[0] }
# Stop on unexpected control flow and supply only an in-memory dummy certificate.
$first = $text.IndexOf('    $cert = Get-ChildItem')
$last = $text.IndexOf('    function Set-ConsoleDriverSignature')
if ($first -lt 0 -or $last -lt $first) {throw 'Unknown signing helper layout'}
$text = $text.Substring(0,$first) + '    $cert = "TEST ONLY"' + [Environment]::NewLine + $text.Substring($last)
$text = $text.Replace('exit 0','return').Replace('exit 1',"throw 'Signing plan failed'")
function Set-AuthenticodeSignature([string]$FilePath,$Certificate,$HashAlgorithm) {
    if($Certificate -ne 'TEST ONLY' -or $HashAlgorithm -ne 'SHA256'){throw 'Unexpected inputs'}
    $signed.Add([IO.Path]::GetFileName($FilePath))
    return [pscustomobject]@{Status='Valid'}
}
function New-FileCatalog($Path,$CatalogFilePath,$CatalogVersion) {
    if($CatalogVersion -ne 2 -or [IO.Path]::GetFileName($CatalogFilePath) -ne "$env:LIVERPOOL_SERVICE.cat"){throw 'Bad catalog'}
}
$pro=$env:LIVERPOOL_RENDER
$env:LIVERPOOL_RENDER="0"
$old=$env:LIVERPOOL_SERVICE
try {
    foreach ($target in 'ps4dod','ps4gpu') {
        $env:LIVERPOOL_SERVICE=$target
        $signed=New-Object 'System.Collections.Generic.List[string]'
        & ([scriptblock]::Create($text))
        if($signed[0] -ne "$target.sys" -or $signed[-1] -ne "$target.cat") {throw 'Unexpected signing order'}
        if($target -eq 'ps4dod' -and $signed.Count -ne 2){throw 'Extra DOD file'}
        if($target -eq 'ps4gpu' -and $signed.Count -ne 12){throw 'Wrong Slim file count'}
        if($signed -match 'amdgpu_wddm_(radv|dxvk)'){throw 'Changing a pinned DLL'}
        Write-Output "PASS $target signing plan, $($signed.Count) files (mock)"
    }
    $env:LIVERPOOL_RENDER="1"
    $signed.Clear()
    & ([scriptblock]::Create($text))
    if(($signed -join ',') -ne 'ps4gpu.sys,ps4gpuumd.dll,vulkan_radeon.dll,bc250d3d_router.dll,bc250d3d.dll,bc250d3d_radeonsi.dll,bc250d3d_router32.dll,bc250d3d_radeonsi32.dll,vulkan_radeon32.dll,ps4gpu_gl.dll,ps4gpu_gl32.dll,ps4gpu.cat'){throw 'Unexpected Pro 3D signing plan'}
    Write-Output 'PASS Pro WDDM signing plan (mock)'
} finally { $env:LIVERPOOL_SERVICE=$old; $env:LIVERPOOL_RENDER=$pro }
