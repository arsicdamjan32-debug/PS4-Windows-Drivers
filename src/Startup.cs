using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// Read-only snapshot of the same active generation selected by state_kernel.c.
// A new request must never erase a crash guard just to make a test pass.
internal partial class Device {
    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    internal DateTime StartUtc,EngineUtc;
    internal int StartLevel=-1;
    internal bool StageRead,ArmMatches,AttemptHeld,GuardClear;
    internal string StageState="Driver guard unavailable",Components="";
    static bool ThisBoot(DateTime utc){
        DateTime now=DateTime.UtcNow;
        return utc!=DateTime.MinValue && utc<=now && (now-utc).TotalMilliseconds<=GetTickCount64();
    }
    internal bool CurrentStart {get{return ThisBoot(StartUtc);}}
    internal bool CurrentEngine {get{return ThisBoot(EngineUtc);}}
    internal bool MayQueue {get{return CurrentStart && CurrentEngine && EngineUtc<=StartUtc &&
        (!StageRead || (ArmMatches && GuardClear && !AttemptHeld));}}
    internal void ObserveArm(int? request,int? arm,int? attempt,int? attemptArm,int? count){
        StageRead=true;
        ArmMatches=request.HasValue && request.Value!=0 && request==arm;
        GuardClear=count==0;
        AttemptHeld=attempt.HasValue && attemptArm.HasValue && attemptArm==arm;
        StageState="Full-table request    "+(!arm.HasValue?"absent":ArmMatches?"matched":"different request")+
            "    /    Unconfirmed starts    "+(count.HasValue?count.Value.ToString():"unknown")+
            "    /    Attempt    "+(!attempt.HasValue?"none":!AttemptHeld?"other request":
            (attempt.Value&0x100)!=0?"previous attempt did not finish":"awaiting confirmation");
    }
    internal void ReadGuard(RegistryKey driver){
        StageRead=true;
        try{
            using(var state=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ps4gpu\SharedState\StateV2")){
                if(state==null)return;
                var key=state.GetValue("Active") as string;
                if(key==null || !Regex.IsMatch(key,@"\A[0-9a-f]{32}\z"))return;
                using(var generation=state.OpenSubKey(@"Generations\"+key)){
                    if(generation==null || !Object.Equals(generation.GetValue("Ready"),2))return;
                    using(var data=generation.OpenSubKey("Data")){
                        if(data==null)return;
                        int? request=driver.GetValue("Ps4GpuStageArm") as int?,arm=data.GetValue("Ps4GpuFullTableArm") as int?;
                        int? level=data.GetValue("Ps4GpuStageTrying") as int?,last=data.GetValue("Ps4GpuStageTryingArm") as int?;
                        int? count=data.GetValue("UnconfirmedStarts") as int?;
                        if(!Object.Equals(state.GetValue("Active"),key) || level.HasValue!=last.HasValue)return;
                        ObserveArm(request,arm,level,last,count);
                    }
                }
            }
        }catch(UnauthorizedAccessException){}catch(IOException){}catch(System.Security.SecurityException){}
    }
    // Report only expected file names, never paths or arbitrary registry strings.
    internal static string Registration(object value,string file){
        var names=value as string[] ?? new[]{value as string};
        foreach(string name in names){
            if(String.IsNullOrEmpty(name) || name.Length>1024 || !name.EndsWith(@"\"+file,StringComparison.OrdinalIgnoreCase))continue;
            if(!name.StartsWith(Environment.SystemDirectory+@"\DriverStore\FileRepository\",StringComparison.OrdinalIgnoreCase)
                || name.Contains(".."))return "unexpected location";
            return File.Exists(name)?"present":"registered file unavailable";
        }
        return value==null?"no registration":"unexpected registration";
    }
    internal void ReadComponents(RegistryKey driver){
        Components="x64 registration    GL "+Registration(driver.GetValue("OpenGLDriverName"),"ps4gpu_gl.dll")+
            "    /    Vulkan "+Registration(driver.GetValue("VulkanDriverName"),"radeon_icd.x86_64.json")+
            "    /    D3D11 "+Registration(driver.GetValue("UserModeDriverName"),"bc250d3d_router.dll");
    }
    internal string BootStatus(uint caps,uint power){
        if(!Found || Excluded || !Bound || !Edk)return Reason;
        if(!Wddm)return "Display only   /   "+Service+" "+Version+"   /   Hardware 3D unavailable";
        string active=(caps&4)!=0?"Live WDDM Stage 8"+((caps&2)==0?"   /   Power unknown":power==1?"   /   D0":"   /   GPU not in D0"):
            (caps&1)!=0?"Live display only":CurrentStart && FullStart?"Stage 8 recorded, live state unknown":
            CurrentStart && StartupProblem?"Startup failed":CurrentStart && StartLevel==0?"Display-only startup recorded":"Live state unconfirmed";
        return active+"   /   Requested "+Stage+"   /   "+Service+" "+Version;
    }
}
