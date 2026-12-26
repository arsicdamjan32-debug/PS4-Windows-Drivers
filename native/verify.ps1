# WDK signability and isolation checks, staged in a new build subdirectory.
param([string]$KitRoot="${env:ProgramFiles(x86)}\Windows Kits\10",[string]$Version='10.0.22621.0')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$verify=Join-Path $KitRoot "Tools\$Version\x64\InfVerif.exe"
$catalog=Join-Path $KitRoot "bin\$Version\x86\Inf2Cat.exe"
$out=Join-Path $root ("build\wdk-"+[guid]::NewGuid().ToString('N'))
foreach($target in '9920','9924','9924-render'){
    $path=Join-Path $out $target
    New-Item -Path $path -ItemType Directory -Force | Out-Null
    $folder=switch ($target){'9920'{'ps4gpu'} '9924'{'Gladius\9924'} '9924-render'{'Gladius\9924\Render'}}
    foreach($line in Get-Content (Join-Path $root 'src\payload.sha256')){
        $device,$file,$sha=$line.Split(' ')
        if($device -ne $target){continue}
        $dest=Join-Path $path $file
        Copy-Item -LiteralPath (Join-Path $root "$folder\$file") -Destination $dest
        if((Get-FileHash -LiteralPath $dest).Hash -ne $sha){throw "Digest mismatch $target $file"}
    }
    $inf=Get-ChildItem -LiteralPath $path -Filter '*.inf'
    if($inf.Count -ne 1){throw 'Missing or ambiguous INF'}
    & $verify $inf.FullName
    if($LASTEXITCODE){throw "INF verification failed $target"}
    & $catalog "/driver:$path" '/os:10_X64,10_CO_X64,10_NI_X64' /uselocaltime
    if($LASTEXITCODE){throw "Catalog generation failed $target"}
    Write-Output "PASS $target $path"
}
