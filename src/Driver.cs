using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

internal static partial class Gpu {
    [DllImport("LiverpoolGpu.dll")] internal static extern IntPtr OpenMonitor(int host);
    [DllImport("LiverpoolGpu.dll")] internal static extern void CloseMonitor(IntPtr handle);
    [DllImport("LiverpoolGpu.dll")] internal static extern int CheckEngineCounters();
    [DllImport("LiverpoolGpu.dll")] internal static extern void SampleGame(IntPtr handle,int pid,out int game,out int temp,out int load);
    [DllImport("LiverpoolGpu.dll")] internal static extern void Sample(IntPtr handle, out int temp, out int load);
    [DllImport("kernel32.dll")] internal static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    internal static string Digest(string path) {
        using(var f=File.OpenRead(path)) using(var hash=SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(f)).Replace("-","");
    }
    internal static string Package() {
        string dir=AppDomain.CurrentDomain.BaseDirectory;
        foreach(string rel in new[]{@"ps4gpu",@"..\ps4gpu"}) {
            string pkg=Path.GetFullPath(Path.Combine(dir,rel));
            if(File.Exists(Path.Combine(pkg,Device.ProOnly?"set-stage.ps1":"ps4gpu.inf"))) return pkg;
        }
        throw new IOException("Keep the Panel folder beside the matching ps4gpu folder.");
    }
    internal static string StageScript() {
        string pkg=Package();
        string cmd=Path.Combine(pkg,"set-stage.cmd");
        string scriptHash=Device.ProOnly?"B70BE0A5EB9036C3AB8EF4ABD1ED25DE6731D7E9F8BC3AE13DC5F090842660A7":
            "E424194BD327DA813E3469C7E75D8D4D5CCE3C687FCD64FE007EC336FDDEC352";
        if(Digest(cmd)!="BA90ACCE1AE37A73D8A337E6BADEDD313777F95CC0E4789307CFEF5B807F2C9B" ||
           Digest(Path.Combine(pkg,"set-stage.ps1"))!=scriptHash)
            throw new IOException("The stage scripts differ from the matching driver kit. Check the source before running them.");
        return cmd;
    }
}
public class Game {
    public string Exe {get;set;}
    public string Arguments {get;set;}
    public string Cover {get;set;}
    public long Seconds {get;set;}
    public long LastPlayed {get;set;}
    public bool ReserveCpu {get;set;}
    public int Priority {get;set;}
    public int[] Options {get;set;}
    public int[] Render {get;set;}
    public override string ToString(){return Path.GetFileName(Exe)+"    -    "+Path.GetDirectoryName(Exe);}
    public static readonly string[] Names={"FRAME_RATE_LIMIT","VSYNC","MAX_FRAME_LATENCY","ANISOTROPY","PERFORMANCE_OVERLAY","RENDER_ON_CPU"};
    public static readonly string[] Titles={"Frame cap","Vertical sync","Frame queue","Anisotropic filtering","D3D11 overlay","Graphics route"};
    public static readonly int[][] Values={new[]{-1,0,30,40,45,50,60,90,120,144,165,180,200,240},new[]{-1,0,1},new[]{-1,1,2,3},new[]{-1,1,2,4,8,16},new[]{-1,0,1},new[]{-1,0,1}};
    public static readonly string[][] Labels={new[]{"Inherit","Uncapped","30 FPS","40 FPS","45 FPS","50 FPS","60 FPS","90 FPS","120 FPS","144 FPS","165 FPS","180 FPS","200 FPS","240 FPS"},new[]{"Inherit","Off","On"},new[]{"Inherit","1 frame","2 frames","3 frames"},new[]{"Inherit","1x","2x","4x","8x","16x"},new[]{"Inherit","Off","On"},new[]{"Inherit","Require PS4 GPU","D3D11 CPU comparison"}};
    public Game(){ Options=new int[Names.Length];Render=new int[RenderOptions.Count]; }
    public void Validate(){
        RenderOptions.Validate(Render);
        if(Priority<0 || Priority>2 || (Arguments??"").Length>2048 || (Arguments??"").Contains("\0"))throw new InvalidDataException("Invalid game launch options.");
        if(String.IsNullOrEmpty(Exe) || !Path.IsPathRooted(Exe) || !String.Equals(Path.GetExtension(Exe),".exe",StringComparison.OrdinalIgnoreCase) || Options==null || Options.Length!=Names.Length) throw new InvalidDataException("Invalid game profile.");
        for(int i=0;i<Options.Length;i++) if(Options[i]<0 || Options[i]>=Values[i].Length)throw new InvalidDataException("Invalid profile value.");
    }
    // One-shot comparison. Ignore saved arguments and per-process driver
    // overrides without modifying the game, profile or parent environment.
    public ProcessStartInfo CleanLaunch(){
        return new Game{Exe=Exe}.LaunchInfo();
    }
    public ProcessStartInfo LaunchInfo(int[] defaults=null,int[] render=null){
        var info=BuildInfo(defaults,render);
        if(!File.Exists(Exe))throw new FileNotFoundException("Select the installed game's executable again.",Exe);
        return info;
    }
    internal ProcessStartInfo BuildInfo(int[] defaults,int[] render){
        Validate();
        if(defaults!=null)new Game{Exe=Exe,Options=defaults}.Validate();
        var info=new ProcessStartInfo(Exe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(Exe),Arguments=Arguments??""};
        RenderOptions.Clean(info);
        var shared=new int[Names.Length];
        for(int i=0;i<Options.Length;i++){
            int v=shared[i]=Values[i][Options[i]==0 && defaults!=null ? defaults[i] : Options[i]];
            if(v>=0)info.EnvironmentVariables["AMDGPU_WDDM_"+Names[i]]=v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        RenderOptions.Apply(info,shared,Render,render);
        return info;
    }
    internal static void ConfigureGl(ProcessStartInfo info,bool hardware){
        foreach(string key in new[]{"LIBGL_ALWAYS_SOFTWARE","GALLIUM_DRIVER","PS4_GL_GDI","WGL_SWAP_INTERVAL","WGL_FORCE_MSAA",
            "PS4_GL_REQUIRE_GPU","PS4_GL_QUEUE","PS4_GL_FPS","PS4_GL_BRIDGE_ONLY","SVGA_FORCE_MSAA","MESA_LOADER_DRIVER_OVERRIDE","MESA_GL_VERSION_OVERRIDE","MESA_GLSL_VERSION_OVERRIDE"})
            info.EnvironmentVariables.Remove(key);
        if(hardware){info.EnvironmentVariables["GALLIUM_DRIVER"]="radeonsi";info.EnvironmentVariables["PS4_GL_REQUIRE_GPU"]="1";}
    }
    // A partial write from an older launcher must not lock users out of GPU setup.
    // Preserve the original bytes. Never replace an existing backup, and let
    // permission and I/O failures propagate instead of assuming invalid data.
    internal static List<Game> LoadForStartup(string path,out string backup){
        backup="";
        try{return Load(path);}
        catch(Exception ex){
            if(!(ex is InvalidDataException || ex is ArgumentException || ex is InvalidOperationException ||
                 ex is FormatException || ex is OverflowException || ex is System.Runtime.Serialization.SerializationException))throw;
            backup=path+".invalid-"+Guid.NewGuid().ToString("N");
            File.Move(path,backup);
            return new List<Game>();
        }
    }
    public static List<Game> Load(string path){
        if(!File.Exists(path)) return new List<Game>();
        var games=new JavaScriptSerializer().Deserialize<List<Game>>(File.ReadAllText(path));
        if(games==null) throw new InvalidDataException("Unable to read game list.");
        foreach(Game g in games){if(g==null)throw new InvalidDataException("Missing game entry.");g.Validate();}
        return games;
    }
    public static void Save(string path,List<Game> games){
        foreach(Game g in games)g.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(games));
        if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
    }
}
