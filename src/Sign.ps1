# Embedded in Liverpool.exe. Only runs in the private, verified staging directory on the console.
$ErrorActionPreference = 'Stop'
try {
    $base = $env:LIVERPOOL_SERVICE
    if ($base -notin @('ps4gpu','ps4dod')) { throw 'Unexpected driver service.' }
    $cert = Get-ChildItem Cert:\LocalMachine\My -CodeSigningCert | Where-Object {
        $_.Subject -eq 'CN=PS4 UEFI Test' -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) -and $_.NotBefore -le (Get-Date)
    } | Sort-Object NotAfter -Descending | Select-Object -First 1
    if (!$cert) {
        $cert = New-SelfSignedCertificate -Subject 'CN=PS4 UEFI Test' -Type CodeSigningCert -CertStoreLocation Cert:\LocalMachine\My -KeyExportPolicy NonExportable -HashAlgorithm SHA256 -NotAfter (Get-Date).AddYears(2)
        foreach ($name in @('Root','TrustedPublisher')) {
            $store = New-Object System.Security.Cryptography.X509Certificates.X509Store($name,'LocalMachine')
            $store.Open('ReadWrite')
            try { $store.Add($cert) } finally { $store.Close() }
        }
    }
    function Set-ConsoleDriverSignature([string]$file) {
        $sig = Set-AuthenticodeSignature -FilePath $file -Certificate $cert -HashAlgorithm SHA256
        if ($sig.Status -ne 'Valid') { throw "Cannot sign $file ($($sig.StatusMessage))" }
    }
    Set-ConsoleDriverSignature ".\$base.sys"
    if ($base -eq 'ps4gpu') {
        # Keep the two DXVK engines and hosted RADV DLLs byte-identical to their config digests.
        foreach ($file in @('ps4gpuumd.dll','vulkan_radeon.dll','bc250d3d_router.dll','bc250d3d.dll','bc250d3d_radeonsi.dll','bc250d3d_router32.dll','bc250d3d_radeonsi32.dll','vulkan_radeon32.dll','ps4gpu_gl.dll','ps4gpu_gl32.dll')) {
            if ($env:LIVERPOOL_RENDER -eq '1' -and $file -notin @('ps4gpuumd.dll','vulkan_radeon.dll','bc250d3d_router.dll','bc250d3d.dll','bc250d3d_radeonsi.dll','ps4gpu_gl.dll')) {continue}
            Set-ConsoleDriverSignature ".\$file"
        }
    }
    $catalog = Join-Path (Get-Location).Path "$base.cat"
    New-FileCatalog -Path (Get-Location).Path -CatalogFilePath $catalog -CatalogVersion 2.0 | Out-Null
    Set-ConsoleDriverSignature $catalog
    exit 0
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
