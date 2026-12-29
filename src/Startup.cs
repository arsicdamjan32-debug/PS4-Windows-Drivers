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
    internal bool StageRead,ArmMatches,AttemptHeld,GuardClear,ArmPresent,TokenPresent,InvalidReceipt;
    internal string Generation="";
    internal DateTime RequestUtc,ResetUtc;
    internal bool InvalidReset,RecoveryArchived;
    internal bool CleanStart {get{return !InvalidReset && !ThisBoot(ResetUtc);}}
    internal int? StartCount;
    internal bool InstallReceipt,NoState;
    internal int? RecoveryToken;
    internal bool RecoveryRequested,HandledAttempt;
    internal string RecoveryReport="";
    internal bool NewRequest {get{return CleanStart && HasRecoveryRecords && Stage=="8" && InstallReceipt && ThisBoot(RequestUtc) && !InvalidReceipt && !AttemptHeld && !ArmPresent;}}
    internal bool InstallNeedsRestart {get{return NewRequest && Edk && SupportedOS && Firmware && TestMode && NoState && !CurrentEngine && !CurrentStart &&
        !EngineProblem && !StartupProblem && (Healthy || DeviceProblem==14);}}
    // PnP and the request publisher can share the same system clock tick.
    // Only the install receipt and an idle Stage 0 entry permit equality.
    bool RequestAfterEngine {get{return RequestUtc>EngineUtc || (NewRequest && EngineIdle && RequestUtc==EngineUtc);}}
    internal bool WaitingForInstall {get{return NewRequest && CurrentEngine && RequestAfterEngine && StartCount==1 && !DesktopConfirmed && !EngineProblem && !StartupProblem;}}
    internal bool ResetPending {get{return Stage=="0" && ThisBoot(ResetUtc);}}
    internal bool ReadyDesktop {get{return CleanStart && (EngineIdle || RecoveryArchived) && CurrentStart && CurrentEngine && EngineUtc<=StartUtc && DesktopConfirmed &&
        StageRead && GuardClear && !ArmPresent && !AttemptHeld && !ResetPending;}}
    internal void ReadReceipt(int? token,object receipt,object time){
        RequestUtc=DateTime.MinValue;
        InvalidReceipt=receipt!=null || time!=null;
        if(!(time is long) || !token.HasValue || token.Value<=0 || !Object.Equals(receipt,token.Value))return;
        try{
            DateTime stamp=DateTime.FromFileTimeUtc((long)time);
            if((long)time>0 && stamp<=DateTime.UtcNow){RequestUtc=stamp;InvalidReceipt=false;}
        }catch(ArgumentOutOfRangeException){}
    }
    internal string StageState="Driver guard unavailable",Components="";
    static bool ThisBoot(DateTime utc){
        DateTime now=DateTime.UtcNow;
        return utc!=DateTime.MinValue && utc<=now && (now-utc).TotalMilliseconds<=GetTickCount64();
    }
    internal bool CurrentStart {get{return ThisBoot(StartUtc);}}
    internal bool CurrentEngine {get{return ThisBoot(EngineUtc);}}
    internal bool MayQueue {get{return CleanStart && CurrentStart && CurrentEngine && EngineUtc<=StartUtc &&
        StageRead && ArmMatches && GuardClear && !AttemptHeld && !InvalidReceipt && RequestUtc<=EngineUtc;}}
    // A saved request alone cannot identify which restart, if any, is safe.
    bool CanContinue8 {get{return Stage=="8" && CanArm && !FullStart && !StartupProblem && !EngineProblem && !QueuePending;}}
    internal bool FirstRestartReady {get{return CanContinue8 && !Queued && ReadyDesktop && TokenPresent &&
        !InvalidReceipt && ThisBoot(RequestUtc) && RequestAfterEngine && (RequestUtc>=StartUtc || NewRequest);}}
    internal bool SecondRestartReady {get{return CanContinue8 && Queued && DesktopConfirmed && MayQueue &&
        (!GuardedQueue || RequestUtc!=DateTime.MinValue);}}
    static bool ValidLevel(int raw){int level=raw & ~0x100;return level>=1 && level<=8;}
    internal void ReadArchive(byte[] record){
        RecoveryReport="";
        if(!Found || record==null || record.Length!=24 || BitConverter.ToUInt32(record,0)!=0x50535201 ||
           BitConverter.ToUInt32(record,4)!=((Convert.ToUInt32(Id,16)<<16)|0x1002u))return;
        int level=BitConverter.ToInt32(record,8);long stamp=BitConverter.ToInt64(record,16);
        if(!ValidLevel(level) || BitConverter.ToInt32(record,12)<=0 || stamp<=0)return;
        try{
            DateTime when=DateTime.FromFileTimeUtc(stamp);
            if(when<=DateTime.UtcNow)RecoveryReport="Previous Stage "+(level&~0x100)+" attempt archived after confirmed Stage 0    "+when.ToString("u");
        }catch(ArgumentOutOfRangeException){}
    }
    internal void ObserveArm(int? request,int? arm,int? attempt,int? attemptArm,int? count,int? recovery=null){
        StageRead=true;
        TokenPresent=request.HasValue && request.Value>0;
        ArmPresent=arm.HasValue;
        ArmMatches=TokenPresent && request==arm;
        StartCount=count;GuardClear=count==0;
        AttemptHeld=attempt.HasValue || attemptArm.HasValue;
        RecoveryToken=TokenPresent && attemptArm==request && attempt.HasValue && ValidLevel(attempt.Value)?request:null;
        RecoveryRequested=Stage=="0" && RecoveryToken.HasValue && recovery==RecoveryToken;
        HandledAttempt=RecoveryToken.HasValue && (attempt.Value&0x100)!=0;
        // liverpool_hw.c records LVP_STAGE_MAX before touching the engines.
        // Its value describes the requested level, never a completed step.
        string guard="";
        if(attempt.HasValue){
            guard="    /    Guard 0x"+attempt.Value.ToString("X");
            if(HasRecoveryRecords && ArmMatches && RecoveryToken.HasValue && Stage=="8"){
                switch(attempt.Value&~0x100){
                    case 7:guard+=" (engine startup record)";break;
                    case 8:guard+=" (adapter reset or repeated restarts)";break;
                }
            }
        }
        StageState="Full-table request    "+(!arm.HasValue?"absent":ArmMatches?"matched":"different request")+
            "    /    Unconfirmed starts    "+(count.HasValue?count.Value.ToString():"unknown")+
            "    /    Attempt    "+(!AttemptHeld?"none":!attempt.HasValue || !attemptArm.HasValue?"incomplete guard":attemptArm!=request?"earlier request":
            (attempt.Value&0x100)!=0?"previous attempt did not finish":"awaiting confirmation")+guard+
            (Stage=="8"?Environment.NewLine+"Stage 8 token    "+(TokenPresent?"present":"missing or invalid")+
            "    /    Request time    "+(InvalidReceipt?"inconsistent":RequestUtc==DateTime.MinValue?"unavailable on older panels":RequestUtc.ToString("u")):"");
    }
    internal const string StatePath=@"SYSTEM\CurrentControlSet\Services\ps4gpu\SharedState\StateV2";
    internal void ReadGuard(RegistryKey driver){
        StageRead=true;
        try{
            var reset=driver.GetValue("Ps4GpuResetTime");
            InvalidReset=reset!=null;
            ResetUtc=DateTime.MinValue;
            if(reset is long && (long)reset>0)try{
                var time=DateTime.FromFileTimeUtc((long)reset);
                if(time<=DateTime.UtcNow){ResetUtc=time;InvalidReset=false;}
            }catch(ArgumentOutOfRangeException){}
            int? request=driver.GetValue("Ps4GpuStageArm") as int?;
            ReadReceipt(request,driver.GetValue("Ps4GpuRequestArm"),driver.GetValue("Ps4GpuRequestTime"));
            InstallReceipt=request.HasValue && request.Value>0 && Object.Equals(driver.GetValue("Ps4GpuInstallArm"),request.Value);
            using(var state=Registry.LocalMachine.OpenSubKey(StatePath)){
                if(state==null || (state.ValueCount==0 && state.SubKeyCount==0)){
                    NoState=true;StageState="No prior generation. Waiting for the first driver start.";return;
                }
                var key=state.GetValue("Active") as string;
                if(key==null || !Regex.IsMatch(key,@"\A[0-9a-f]{32}\z"))return;
                using(var generation=state.OpenSubKey(@"Generations\"+key)){
                    if(generation==null || !Object.Equals(generation.GetValue("Ready"),2))return;
                    using(var data=generation.OpenSubKey("Data")){
                        if(data==null)return;
                        int? arm=data.GetValue("Ps4GpuFullTableArm") as int?;
                        int? level=data.GetValue("Ps4GpuStageTrying") as int?,last=data.GetValue("Ps4GpuStageTryingArm") as int?;
                        int? count=data.GetValue("UnconfirmedStarts") as int?;
                        if(!Object.Equals(state.GetValue("Active"),key))return;
                        foreach(var field in new[]{"Ps4GpuFullTableArm","Ps4GpuStageTrying","Ps4GpuStageTryingArm"}){
                            object raw=data.GetValue(field);
                            if(raw!=null && !(raw is int)){StageState="Invalid driver guard type";return;}
                        }
                        Generation=key;
                        ObserveArm(request,arm,level,last,count,driver.GetValue("Ps4GpuRecoverArm") as int?);
                        ReadArchive(data.GetValue("Ps4GpuLastAttempt") as byte[]);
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
            "    /    D3D11 "+Registration(driver.GetValue("UserModeDriverName"),"bc250d3d_router.dll")+
            "    /    D3D12 "+Registration(driver.GetValue("UserModeDriverName"),"amdgpu_wddm_d3d12.dll")+Environment.NewLine+
            "x86 registration    GL "+Registration(driver.GetValue("OpenGLDriverNameWow"),"ps4gpu_gl32.dll")+
            "    /    Vulkan "+Registration(driver.GetValue("VulkanDriverNameWow"),"radeon_icd32.json")+
            "    /    D3D11 "+Registration(driver.GetValue("UserModeDriverNameWow"),"bc250d3d_router32.dll");
    }
    internal string SavedStage {
        get {
            if(InvalidReset)return "Invalid reset record / Return to Stage 0";
            if(ResetPending)return "Stage 0 saved / Restart once";
            if(Stage=="unknown")return "Saved stage unknown / Check startup details";
            if(Stage!="8")return "Stage "+Stage+" saved";
            if(OldWddm)return "Stage 8 saved / Return to Stage 0 before updating";
            if((CurrentEngine && EngineProblem) || (CurrentStart && StartupProblem))return "Stage 8 saved / Save a report and return to Stage 0";
            if(CurrentStart && FullStart)return "Verify with Draw test";
            if(AttemptHeld)return "Stage 8 saved / Stop and save a report";
            if(CurrentEngine && (QueuePending || (Queued && CurrentStart && !DesktopConfirmed)))
                return "Stage 8 saved / Wait for desktop confirmation";
            if(WaitingForInstall)return "Stage 8 saved / Waiting for desktop";
            if(InstallNeedsRestart)return "Stage 8 saved / Restart 1 of 2";
            if(FirstRestartReady)return "Stage 8 saved / Restart 1 of 2";
            if(SecondRestartReady)return "Stage 8 queued / Restart 2 of 2 if stable";
            return "Stage 8 saved / Stop and save a report";
        }
    }
    internal string StartupAdvice(uint caps,uint power){
        if((CurrentEngine && EngineProblem) || (CurrentStart && StartupProblem))return StageAdvice;
        if(Stage=="8" && Bound && Wddm){
            if((caps&4)!=0)return (caps&2)!=0 && power==1?
                "Stage 8 is active. Run Draw test, then Run GPU tests. Check the result for the API your game uses.":
                "Stage 8 is active. Confirm GPU power is D0 before running tests.";
            if((caps&1)!=0 && CurrentStart && FullStart)return "Live display only conflicts with the startup record. Stop and save a report.";
        }
        return StageAdvice;
    }
    internal string BootStatus(uint caps,uint power){
        if(InstallNeedsRestart && Edk && !Excluded)return "Driver installed   /   "+SavedStage+"   /   "+Service+" "+Version;
        if(!Found || Excluded || !Bound || !Edk)return Reason;
        if(!Wddm)return "Display only   /   "+Service+" "+Version+"   /   Hardware 3D unavailable";
        string active=(caps&4)!=0?"Live WDDM Stage 8"+((caps&2)==0?"   /   Power unknown":power==1?"   /   D0":"   /   GPU not in D0"):
            (caps&1)!=0?"Live display only":CurrentStart && FullStart?"Stage 8 recorded, live state unknown":
            CurrentStart && StartupProblem?"Startup failed":CurrentStart && StartLevel==0?"Display-only startup recorded":"Live state unconfirmed";
        string next=SavedStage;
        bool failed=(CurrentEngine && EngineProblem) || (CurrentStart && StartupProblem);
        if(Stage=="8" && (caps&4)!=0 && !failed)next=(caps&2)!=0 && power==1?"Verify with Draw test":"Check GPU power";
        else if(Stage=="8" && (caps&1)!=0 && CurrentStart && FullStart && !failed)next="Stage 8 saved / Save a report";
        return active+"   /   "+next+"   /   "+Service+" "+Version;
    }
}
