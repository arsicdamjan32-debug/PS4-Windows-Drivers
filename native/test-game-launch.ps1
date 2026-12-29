param([string]$Root=(Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference='Stop'
$source=Get-Content -LiteralPath (Join-Path $Root 'src/Library.cs') -Raw -Encoding UTF8
function Read-Function([string]$Text,[string]$Signature) {
    $start=$Text.IndexOf($Signature,[StringComparison]::Ordinal)
    if($start -lt 0){throw ('Missing source function '+$Signature)}
    $open=$Text.IndexOf('{',$start);$depth=1;$end=$open+1
    while($depth -gt 0 -and $end -lt $Text.Length){
        if($Text[$end] -eq '{'){$depth++}elseif($Text[$end] -eq '}'){$depth--}
        $end++
    }
    if($depth -ne 0){throw 'Incomplete source function'}
    return $Text.Substring($start,$end-$start)
}
$routes=Read-Function $source 'static int DirectRoutes('
$require=Read-Function $source 'static void RequireGameFiles('
$constants=[regex]::Match($source,'const int GlRoute=[^;]+;').Value
if(!$constants){throw 'Missing API route constants'}
$graphics=Get-Content -LiteralPath (Join-Path $Root 'src/GraphicsTests.cs') -Raw -Encoding UTF8
$probe=Read-Function $graphics 'static bool ProbeSucceeded('
$wow=Read-Function $graphics 'internal static bool WowTestAvailable('
$testConstants=[regex]::Match($graphics,'const int HardwareTests=[^;]+;').Value
$testNames=[regex]::Match($graphics,'static readonly string\[\] apiNames=[^;]+;').Value
if(!$testConstants -or !$testNames){throw 'Missing graphics test table'}
$test=@'
using System;
using System.IO;
class LaunchChecks {
    static int checks;
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;}
    static string GameType(string file){return "64-bit";}
    static bool HasSoftwareReceipt(string file){return false;}
    static int Main(){
        string root=Path.Combine(Path.GetTempPath(),"Liverpool-launch-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try {
            Check(DirectRoutes("Direct imports    msvcr100.dll, d3d9.dll, d3dx9_43.dll")==16,"Recognize the reported PES 2014 D3D9 import");
            Check(DirectRoutes("Direct imports    D3D9.DLL, d3d11.dll")==20,"Keep D3D9 separate from D3D11");
            Check(DirectRoutes("Direct imports    d3dx9_43.dll, dxgi.dll")==0,"Helper imports do not establish a rendering API");
            Check(DirectRoutes("Direct imports    opengl32.dll\nMissing d3d9.dll")==1,"Only direct imports select preflight routes");
            Check(WowTestAvailable(0) && WowTestAvailable(1) && WowTestAvailable(2) && WowTestAvailable(4),"All four x86 hardware APIs are covered");
            Check(!WowTestAvailable(-1) && !WowTestAvailable(3) && !WowTestAvailable(5),"x86 skips x64-only D3D12 and software rows");
            Check(!ProbeSucceeded(4,"Passed    D3D11 WARP (software)"),"A software comparison does not verify D3D9");
            Check(!ProbeSucceeded(4,"Passed    Host D3D9 HAL / 230400 pixels verified / accepted 4 presents"),"A host adapter does not verify PS4 D3D9");
            Check(!ProbeSucceeded(4,"Passed    PS4 D3D9 HAL / accepted 4 presents"),"D3D9 requires validated pixels");
            Check(!ProbeSucceeded(4,"Passed    PS4 D3D9 HAL / 230400 pixels verified"),"D3D9 requires accepted presents");
            Check(ProbeSucceeded(4,"Passed    PS4 D3D9 HAL / 230400 pixels verified / accepted 4 presents"),"Only the complete matching D3D9 result passes");
            string exe=Path.Combine(root,"test.exe");
            File.WriteAllText(Path.Combine(root,"d3d9.dll"),"fixture, never loaded");
            bool rejected=false;
            try {RequireGameFiles(exe,16);} catch(InvalidOperationException){rejected=true;}
            Check(rejected,"A local D3D9 DLL can override the tested system route");
            RequireGameFiles(exe,1);checks++;
            File.Delete(Path.Combine(root,"d3d9.dll"));
            File.WriteAllText(Path.Combine(root,"dxgi.dll"),"fixture, never loaded");
            rejected=false;try {RequireGameFiles(exe,16);}catch(InvalidOperationException){rejected=true;}
            Check(!rejected,"D3D9 does not import a local DXGI wrapper automatically");
            Console.WriteLine("PASS "+checks+" game route and local override checks");
            return 0;
        } finally {
            foreach(string name in new[]{"d3d9.dll","dxgi.dll"}){string p=Path.Combine(root,name);if(File.Exists(p))File.Delete(p);}
            Directory.Delete(root);
        }
    }
}
'@
$newline=[Environment]::NewLine
$test=$test.Replace('    static int Main(){',($constants,$routes,$require,$probe,$wow,$testConstants,$testNames,'    static int Main(){' -join $newline))
$build=Join-Path $Root 'build/game-launch-checks'
New-Item -ItemType Directory -Path $build -Force | Out-Null
$file=Join-Path $build 'GameLaunchChecks.cs';$exe=Join-Path $build 'GameLaunchChecks.exe'
[IO.File]::WriteAllText($file,$test,(New-Object Text.UTF8Encoding($false)))
$csc=Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /optimize+ ('/out:'+$exe) $file
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
& $exe
exit $LASTEXITCODE
