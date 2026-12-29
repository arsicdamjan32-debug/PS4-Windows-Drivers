using System;
using System.IO;

using System.Text;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

internal partial class Device {
#if PRO_ONLY
    internal static readonly bool ProOnly=true;
#else
    internal static readonly bool ProOnly=false;
#endif
    public bool Excluded {get{return ProOnly && Found && Id!="9924";}}
    public string Name="No PS4 graphics device detected", Service="", Version="", Stage="unknown", Id="", Instance="", Marker="", Inf="", Hardware="";
    public bool Bound,Firmware,Ambiguous,TestMode,SupportedOS;
    public bool ExplicitRender=false;
    public bool Found {get{return Id.Length!=0;}}
    public bool Edk {get{return Found && Marker.Length>0 && !Ambiguous;}}
    public bool Liverpool {get{return Id=="9920" || Id=="9922" || Id=="9923";}}
    internal const string BaseVersion="1.0.16.0", ProVersion="1.1.0.11", DisplayVersion="1.0.0.14";
    internal string RenderVersion {get{return Liverpool?BaseVersion:ProVersion;}}
    internal bool FullConfirmed;
    internal bool LatestRender {get{return !Excluded && (Liverpool || Id=="9924") &&
        Service.Equals("ps4gpu",StringComparison.OrdinalIgnoreCase) && Version==RenderVersion;}}
    // The 0.9.0 through 0.9.4 renderers use the same guard and recovery records.
    internal bool PreviousRender {get{return !Excluded && Service.Equals("ps4gpu",StringComparison.OrdinalIgnoreCase) &&
        (Liverpool?(Version=="1.0.13.0" || Version=="1.0.14.0" || Version=="1.0.15.0"):
         Id=="9924" && (Version=="1.1.0.8" || Version=="1.1.0.9" || Version=="1.1.0.10"));}}
    internal bool HasRecoveryRecords {get{return LatestRender || PreviousRender;}}
    public bool Pro3D {get{return Id=="9924" && Service.Equals("ps4gpu",StringComparison.OrdinalIgnoreCase) && (Version=="1.1.0.0" || Version=="1.1.0.1" || Version=="1.1.0.2" || Version=="1.1.0.3" || Version=="1.1.0.4" || Version=="1.1.0.5" || Version=="1.1.0.6" || Version=="1.1.0.7" || PreviousRender || Version==ProVersion);}}
    public bool Wddm {get{return !Excluded && (Liverpool || Pro3D);}}
    // The active display service stays ps4dod even when setup now offers ps4gpu.
    internal bool ProDisplayService {get{return Id=="9924" && Service.Equals("ps4dod",StringComparison.OrdinalIgnoreCase);}}
    public bool Offer3D {get{return ProDisplayService && Bound && Healthy && Version==DisplayVersion;}}
    bool InstallReady {get{return !Excluded && Edk && TestMode && SupportedOS && Firmware && !PendingCopy && !CopyUnresolved &&
        !String.IsNullOrEmpty(Hardware) && HardwareId(Id,new[]{Hardware})==Hardware;}}
    public bool CanInstall3D {get{return Offer3D && InstallReady;}}
    // CM_PROB_FAILED_INSTALL can be reported before Windows assigns a class.
    // Never treat a failed load of an installed driver as a clean first install.
    internal bool MissingPackage {get{return !Bound && DeviceProblem==28 && Service=="" && Version=="" && !HasDriverKey;}}
    internal bool HasDriverKey;
    public bool CanInstallFresh3D {get{return (Liverpool || Id=="9924") && (Healthy || MissingPackage) && InstallReady &&
        ((!Bound && (Service=="" || Service.Equals("BasicDisplay",StringComparison.OrdinalIgnoreCase))) ||
         (Id=="9924" && Bound && Service.Equals("ps4dod",StringComparison.OrdinalIgnoreCase) && (Version=="1.0.0.9" || Version=="1.0.0.10" || Version=="1.0.0.11" || Version=="1.0.0.12" || Version=="1.0.0.13")));}}
    public bool Select3D {get{return Id=="9924" && (ExplicitRender?CanInstallFresh3D:CanInstall3D || Pro3D);}}
    public string Payload {get{return Select3D?"9924-render":Id;}}
    internal const int CopyOnce=unchecked((int)0x99240301u);
    public bool PendingCopy,CopyReady;
    internal bool CopyUnresolved {get;private set;}
    public string CopyReport="",DriverKey="";
    public bool CanCopy {get{return Edk && SupportedOS && Current && !Pro3D && Id=="9924" && Firmware && TestMode && CopyReady && !PendingCopy && !CopyUnresolved;}}
    internal static bool ValidProbe(byte[] data){
        return data!=null && data.Length==40 && ReadProReport(data)!="" && BitConverter.ToUInt32(data,16)==2 &&
            BitConverter.ToUInt32(data,20)==1 && BitConverter.ToUInt32(data,28)==1 && BitConverter.ToUInt32(data,32)==2;
    }
    internal void ObserveCopy(byte[] data){
        CopyReport=ReadCopy(data);
        CopyUnresolved=CopyReport.Length!=0 && BitConverter.ToUInt32(data,4)==9;
    }
    internal static string ReadCopy(byte[] data){
        if(data==null || data.Length!=24 || BitConverter.ToInt32(data,0)!=CopyOnce)return "";
        uint state=BitConverter.ToUInt32(data,4),moves=BitConverter.ToUInt32(data,8),fills=BitConverter.ToUInt32(data,12);
        long stamp=BitConverter.ToInt64(data,16);
        if(state>9 || stamp<=0 || (state<6 && (moves!=0 || fills!=0)))return "";
        string[] states={"CPU display","Display handoff or MSI check failed","Gladius firmware check failed","VRAM or BAR check failed",
            "SDMA0 unavailable or busy","SDMA self-test incomplete or failed","SDMA self-test passed","SDMA stopped","SDMA transfer failed, CPU fallback",
            "SDMA completion unconfirmed, display copies paused"};
        try{return states[state]+"    /    "+moves+" moves    "+fills+" fills    /    "+DateTime.FromFileTimeUtc(stamp).ToString("u");}
        catch(ArgumentOutOfRangeException){return "";}
    }
    public string EngineReport="";
    public bool EngineIdle,Queued,QueuePending,EngineProblem,DesktopConfirmed,FullStart;
    public string StageAdvice {
        get {
            if(InvalidReset)return "Invalid reset record. Save a report and select Return to Stage 0 before another test.";
            if(InstallNeedsRestart)return "Stage 8 saved with the driver. Restart once, wait two minutes, reopen Liverpool and refresh.";
            if(!Bound && CanResetStage)return ResetPending?"Stage 0 saved. Restart once, then check Device Manager.":
                PnpStatus+". Save a report and return to Stage 0 before retrying.";
            if(!Wddm || !Bound)return "";
            if(ResetPending)return "Stage 0 saved. Restart Windows before updating or testing the driver.";
            if(OldWddm && Stage!="0")return "Older driver. Select Stage 0 and restart before using Update driver. Do not request Stage 8 again.";
            if(!Current)return "";
            if(Stage=="8" && HandledAttempt && ArmMatches && CurrentStart && DesktopConfirmed && !FullStart)
                return "The display driver started. A previous Stage 8 attempt did not finish. Save a report, then select Return to Stage 0. Do not reinstall or repeat Stage 8.";
            if(CurrentEngine && EngineProblem){
                if(EngineReport.StartsWith("MSI "))return "No message interrupt assigned. Save a report and return to Stage 0. Leave firmware routing unchanged.";
                if(EngineReport.StartsWith("POST "))return "The POST framebuffer and scanout do not match. Save a report and return to Stage 0.";
                if(EngineReport.StartsWith("Display timing"))return "The inherited timing failed the 1080p check. Save a report and return to Stage 0.";
                return "Engine check failed or incomplete. Save a report and return to Stage 0.";
            }
            if(CurrentStart && StartupProblem)return "Startup failed or incomplete. Save a report and return to Stage 0.";
            if(RecoveryUpgrade)return "The prior test is still guarded. Update at Stage 0 to archive it after a stable desktop. No new GPU test will start.";
            if(Stage=="0" && AttemptHeld && RecoveryToken.HasValue && !RecoveryRequested)
                return "Save a report, then select Return to Stage 0 to recover the previous test. Do not repeat Stage 8.";
            if(Stage=="0" && AttemptHeld && RecoveryRequested && HasRecoveryRecords)
                return "Waiting for Stage 0 to archive the previous attempt. Leave the desktop running for two minutes, then refresh.";
            if(Stage=="0" && !ReadyDesktop)return AttemptHeld || ArmPresent?"Startup guard still present. Save a report before changing stages.":"Stage 0 needs a confirmed desktop and a clear guard. Wait two minutes and select Refresh.";
            if(Stage!="8")return "";
            if(CurrentStart && FullStart)return "Stage 8 startup recorded. Run Draw test to check 3D rendering.";
            if(AttemptHeld)return "Stage 8 is unconfirmed. Save a report. Use Stage 0 for recovery and do not repeat Stage 8.";
            if(WaitingForInstall)return "Stage 8 saved during installation. Wait for the new desktop to confirm, then refresh. Do not restart yet.";
            if(QueuePending && CurrentEngine)return "Wait for desktop confirmation. Leave Windows running for two minutes, then select Refresh. Do not restart yet.";
            if(!CurrentStart || !CurrentEngine)return "Stage 8 saved. No matching startup records from this boot. Stop restarting and save a report.";
            if(!CanArm)return "Stage 8 saved. Check firmware, Test Mode and driver status before continuing. Save a report and return to Stage 0.";
            if(SecondRestartReady)return "Stage 8 queued. If the desktop is stable, restart once more for full WDDM.";
            if(Queued && !DesktopConfirmed)return "Wait for desktop confirmation and select Refresh. Do not restart yet.";
            if(!GuardClear)return "Startup is unconfirmed or the guard is unavailable. Wait and refresh before making changes.";
            if(!TokenPresent || InvalidReceipt || (ArmPresent && !ArmMatches))return "Stage 8 request is missing or inconsistent. Save a report and return to Stage 0.";
            if(FirstRestartReady)
                return "Step 1 of 2. Request saved after startup. Restart Windows once, wait two minutes and refresh.";
            if(!ArmPresent && RequestUtc==DateTime.MinValue)return "Stage 8 has no queued start or request time. Save a report and use Stage 0 for recovery.";
            return "Driver did not confirm the Stage 8 queue. Stop restarting. Save a report and return to Stage 0.";
        }
    }
    public bool StartupProblem;
    internal void ReadEngine(byte[] data){
        EngineReport="";EngineIdle=RecoveryArchived=Queued=QueuePending=EngineProblem=false;EngineUtc=DateTime.MinValue;
        if(!Wddm || data==null || data.Length!=24 || BitConverter.ToUInt32(data,0)!=0x50534701u ||
           BitConverter.ToUInt32(data,4)!=((Convert.ToUInt32(Id,16)<<16)|0x1002u))return;
        string[] steps={"No engine test","Display, memory and firmware","GART","Interrupts","GFX ring","SDMA","GPU virtual memory","Paging","Full WDDM startup","Stage 8 request","BAR5 mapping","Display timing","Stage request read or validation","MSI interrupt assignment","POST framebuffer and scanout","Stage 0 recovery archive"};
        uint step=BitConverter.ToUInt32(data,8),code=BitConverter.ToUInt32(data,12);
        long time=BitConverter.ToInt64(data,16);
        if(step>=steps.Length || time<=0 || (step>=12 && step<=14 && (code<0x80000000u || (!HasRecoveryRecords && !Pro3D))) ||
           (step==15 && (!HasRecoveryRecords || (code!=0 && code<0x80000000u))))return;
        try{
            DateTime utc=EngineUtc=DateTime.FromFileTimeUtc(time);
            EngineIdle=step==0 && code==0;
            RecoveryArchived=step==15 && code==0;
            Queued=step==9 && code==0;
            QueuePending=GuardedQueue && step==9 && code==259;
            EngineProblem=code!=0 && !QueuePending;
            string result=QueuePending?"waiting for desktop confirmation":code==0?(step==0?"":"passed"):code==259?"incomplete":"failed 0x"+code.ToString("X8");
            EngineReport=steps[step]+"    "+result+"    "+utc.ToString("u");}
        catch(ArgumentOutOfRangeException){}
    }
    public string ProReport="", StartReport="", LastStart="", StartFrames="", StartVolume="";
    internal bool GuardedQueue {get{return HasRecoveryRecords || (Pro3D && (Version=="1.1.0.6" || Version=="1.1.0.7"));}}
    public bool Current {get{return Bound && (HasRecoveryRecords || (Liverpool?(Version=="1.0.10.0" || Version=="1.0.11.0" || Version=="1.0.12.0"):Pro3D?
        (Version=="1.1.0.5" || Version=="1.1.0.6" || Version=="1.1.0.7"):Id=="9924" && Version==DisplayVersion && Service.Equals("ps4dod",StringComparison.OrdinalIgnoreCase)));}}
    // This historical record never authorizes a driver change or a game launch.
    internal void ReadStart(byte[] data){
        StartReport=LastStart=StartFrames=StartVolume="";FullConfirmed=DesktopConfirmed=FullStart=StartupProblem=false;StartUtc=DateTime.MinValue;StartLevel=-1;
        if(!Found || data==null || data.Length!=72 || BitConverter.ToUInt32(data,0)!=0x50533401u ||
           BitConverter.ToUInt32(data,4)!=((Convert.ToUInt32(Id,16)<<16)|0x1002u))return;
        uint state=BitConverter.ToUInt32(data,8), code=BitConverter.ToUInt32(data,12), level=BitConverter.ToUInt32(data,16);
        uint width=BitConverter.ToUInt32(data,20), height=BitConverter.ToUInt32(data,24), pitch=BitConverter.ToUInt32(data,28);
        long stamp=BitConverter.ToInt64(data,32);
        ulong frames=BitConverter.ToUInt64(data,40), regions=BitConverter.ToUInt64(data,48), copies=BitConverter.ToUInt64(data,56), bytes=BitConverter.ToUInt64(data,64);
        if(state<1 || state>6 || level>8 || (!Wddm && level!=0) || stamp<=0 || copies>regions)return;
        DateTime utc;try{utc=DateTime.FromFileTimeUtc(stamp);}catch(ArgumentOutOfRangeException){return;}
        bool started=state==2 || state==3 || state==6;
        if(started && (width==0 || width>4096 || height==0 || height>4096 || pitch<width*4 || pitch>65536))return;
        StartUtc=utc;StartLevel=started?(int)level:-1;
        StartupProblem=state==4 || state==6;
        DesktopConfirmed=state==3 && level==0 && code==0;
        FullStart=(state==2 || state==3) && level==8 && code==0;
        FullConfirmed=FullStart && state==3;
        string phase=new[]{"","starting","awaiting confirmation","desktop confirmed","start failed","stopped","confirmation failed"}[state];
        string mode=level==8?"WDDM stage 8":level==0?"display only":"display with stage "+level;
        LastStart="Last record    "+(started?mode+"    /    ":"")+phase;
        if(state==4 || state==6)LastStart+="    0x"+code.ToString("X8");
        StartReport=LastStart+"    /    "+utc.ToString("u");
        if(started)StartReport+=Environment.NewLine+"Screen    "+width+" x "+height+"    /    row pitch "+pitch+" bytes";
        if(started && level!=8 && frames>0){
            StartFrames=frames.ToString("N0");StartVolume=(bytes/1048576.0).ToString("N1")+" MiB";
            StartReport+=Environment.NewLine+"Startup    "+StartFrames+" presents    /    "+regions+" input regions    /    "+copies+" regions copied    /    "+StartVolume;
        }
    }
    internal static string ReadProReport(byte[] data){
        if(data==null || data.Length<4)return "";
        uint tag=BitConverter.ToUInt32(data,0);
        bool extended=data.Length==40 && tag==0x99240002u;
        if(!extended && !(data.Length==28 && tag==0x99240001u))return "";
        uint range=BitConverter.ToUInt32(data,4), mem=BitConverter.ToUInt32(data,8), pitch=BitConverter.ToUInt32(data,12);
        uint irq=BitConverter.ToUInt32(data,16), surface=BitConverter.ToUInt32(data,20), post=BitConverter.ToUInt32(data,24);
        if(irq>2 || surface>1 || post>1)return "";
        string engines="";
        if(extended){
            uint mapping=BitConverter.ToUInt32(data,28), dma0=BitConverter.ToUInt32(data,32), dma1=BitConverter.ToUInt32(data,36);
            if(mapping>1 || dma0>2 || dma1>2)return "";
            string[] states={"unavailable","HALT clear","halted"};
            engines=Environment.NewLine+"EDK II VRAM mapping    "+(mapping==1?"matches":"check mapping")+
                "    SDMA0 "+states[dma0]+"    SDMA1 "+states[dma1]+"    (read-only at startup)";
        }
        return "Last Gladius probe    VRAM range "+range+" MiB    CONFIG_MEMSIZE "+mem+" MiB    "+(range==mem && mem>=64 && mem<=8192?"consistent":"check reservation")+
            "    IRQ "+new[]{"none","line","MSI"}[irq]+Environment.NewLine+"DCE8    pitch "+pitch+" pixels    GOP surface "+(surface==1?"verified":"unconfirmed")+"    POST "+(post==1?"present":"missing")+engines;
    }
    public bool Healthy;
    internal uint? DeviceProblem;
    internal string PnpStatus {
        get{
            if(!Found || Ambiguous || Excluded)return "No unique supported display device";
            if(Healthy)return (Bound?"Driver started":"Awaiting Liverpool driver")+"    /    "+(Service==""?"No service":Service)+" "+Version;
            if(!DeviceProblem.HasValue)return "Windows device status unavailable";
            string hint;
            switch(DeviceProblem.Value){
                case 0:hint="Display device has not started";break;
                case 10:hint="Driver failed to start. Save a report before retrying";break;
                case 14:hint="Windows needs a restart to finish installation";break;
                case 22:hint="Display device disabled";break;
                case 28:hint="Driver missing. Check the package and SetupAPI log";break;
                case 31:case 39:hint="Driver load failed. Check the SetupAPI log";break;
                case 43:hint="Device reported a problem. Save a report";break;
                case 52:hint="Windows rejected the signature. Check Test Mode and signing";break;
                default:hint="Check the display device in Device Manager";break;
            }
            return "Windows code "+DeviceProblem.Value+"    /    "+hint;
        }
    }
    public string StoreStatus="PS4F missing";
    public bool OldDisplay {get{return Healthy && Service.Equals("ps4dod",StringComparison.OrdinalIgnoreCase) && (Version=="1.0.0.1" || (Id=="9924" && (Version=="1.0.0.2" || Version=="1.0.0.3" || Version=="1.0.0.4" || Version=="1.0.0.5" || Version=="1.0.0.6" || Version=="1.0.0.7" || Version=="1.0.0.8" || Version=="1.0.0.9" || Version=="1.0.0.10" || Version=="1.0.0.11")));}}
    public bool OldLiverpool {get{return Bound && KnownOldLiverpool;}}
    bool KnownOldLiverpool {get{return Liverpool && (Version=="1.0.9.0" || Version=="1.0.7.0" || Version=="1.0.8.0" || Version=="1.0.6.0" || Version=="1.0.5.0" || Version=="1.0.4.0" || Version=="1.0.3.0" || (Id=="9923" && (Version=="1.0.2.0" || Version=="1.0.2.1")));}}
    public bool OldWddm {get{return OldLiverpool || (Pro3D && Bound && (Version=="1.1.0.0" || Version=="1.1.0.1" || Version=="1.1.0.2" || Version=="1.1.0.3" || Version=="1.1.0.4"));}}
    // A previous renderer may only be upgraded from Stage 0. A failed
    // attempt remains locked until the new KMD confirms a stable desktop.
    internal bool RecoveryUpgrade {get{return !LatestRender && CleanStart && (EngineIdle || RecoveryArchived) && CanArm && Stage=="0" && RecoveryRequested &&
        CurrentStart && CurrentEngine && EngineUtc<=StartUtc && DesktopConfirmed && !ResetPending &&
        StageRead && GuardClear && !ArmPresent && !FullStart && !StartupProblem && !EngineProblem && !Queued && !QueuePending;}}
    public bool Upgrade {get{return OldDisplay || (OldWddm && Stage=="0" && CleanStart && !FullStart && !ArmPresent && !AttemptHeld) ||
        (!LatestRender && ReadyToUpgrade) || RecoveryUpgrade;}}
    public bool CancelOldCopy {get{return Bound && Id=="9924" && OldDisplay && (Version=="1.0.0.5" || Version=="1.0.0.6" || Version=="1.0.0.7" || Version=="1.0.0.8" || Version=="1.0.0.9" || Version=="1.0.0.10" || Version=="1.0.0.11") && PendingCopy;}}
    public bool CanArm {get{return CanRender && SupportedOS && Current && Firmware && TestMode;}}
    public bool CanRequest8 {get{return LatestRender && ReadyToUpgrade;}}
    internal bool ReadyToUpgrade {get{return CanArm && Stage=="0" && ReadyDesktop && !FullStart && !StartupProblem && !EngineProblem && !Queued && !QueuePending;}}
    // A failed PnP start must never qualify for an engine test. The same
    // present, identified display can still be returned to its safe mode.
    internal bool CanResetStage {
        get{
            if(!Edk || !Wddm || !Service.Equals("ps4gpu",StringComparison.OrdinalIgnoreCase) ||
               String.IsNullOrEmpty(Hardware) || HardwareId(Id,new[]{Hardware})!=Hardware || Identify(Instance).Id!=Id)return false;
            if(!Pro3D && !KnownOldLiverpool && !HasRecoveryRecords && Version!="1.0.10.0" &&
               Version!="1.0.11.0" && Version!="1.0.12.0")return false;
            return Bound && Healthy || (!Bound && !Healthy && (DeviceProblem==10 || DeviceProblem==31 ||
                DeviceProblem==39 || DeviceProblem==43 || DeviceProblem==52));
        }
    }
    public bool CanRender {get{return Wddm && Bound && Edk;}}
    public string Target {get{return Liverpool || Select3D?"ps4gpu":"ps4dod";}}
    public string Reason {
        get {
            if(Ambiguous) return "Multiple PS4 display devices found. Installation is blocked.";
            if(!Found) return "Offline mode. Open this panel in Windows on your PS4 to detect the model.";
            if(Excluded) return "PS4 Pro only (CUH-7xxx). This kit cannot install drivers on Fat or Slim consoles.";
            if(!Edk) return "No matching 42EDK II ACPI table. Installation is blocked.";
            if(!SupportedOS) return "Requires Windows x64 build 19041 or newer.";
            if(CopyUnresolved)return "SDMA completion unconfirmed. Save a report. Do not repeat the test or replace the driver.";
            if(ExplicitRender || Offer3D){
                if(PendingCopy)return "Cancel the queued 2D test before installing the Pro 3D test driver.";
                if(!Firmware)return StoreStatus+". Pro 3D requires matching Gladius firmware.";
                if(!TestMode)return "Pro 3D requires Windows Test Mode.";
                if(ExplicitRender)return CanInstallFresh3D?"":"Pro 3D setup requires a supported device state and matching hardware ID.";
                return CanInstall3D?"":"Missing or mismatched hardware ID. Check Device Manager.";
            }
            if(CancelOldCopy)return "Cancel the pending 2D test before updating the Pro display driver.";
            if(InvalidReset || ResetPending || (OldWddm && Stage!="0"))return StageAdvice;
            if(OldWddm && FullStart)return "Restart into Stage 0 before updating the driver.";
            if(Current && Wddm && ((CurrentEngine && EngineProblem) || (CurrentStart && StartupProblem)))return StageAdvice;
            if(Bound && !Upgrade && Wddm && !Firmware)return StoreStatus+". Stage 8 requires matching GPU firmware.";
            if(Bound && !Upgrade && StageAdvice!="")return StageAdvice;
            if(Current && Wddm && (EngineProblem || StartupProblem))return "Previous startup problem. Save a report before requesting Stage 8.";
            if(Bound && !Upgrade) return CanRequest8?"Stage 0 confirmed. Select Stage 8 once to request the optional 3D test.":"Check the driver version and startup details before making changes.";
            if(!Healthy && !MissingPackage)return CanResetStage?StageAdvice:PnpStatus;
            if(!TestMode) return "This package requires Windows Test Mode. Check Setup in the 42EDK II dashboard.";
            if(!Upgrade && Service.Length!=0 && !Service.Equals("BasicDisplay",StringComparison.OrdinalIgnoreCase)) return "Another driver or device error is present. Check Device Manager before installing.";
            if(Hardware.Length==0)return "No matching Plug and Play hardware ID. Check the display device in Device Manager.";
            return "";
        }
    }
    internal static string HardwareId(string id,string[] values){
        foreach(string value in values??new string[0]){
            var item=Identify(value);
            if(item.Found && item.Id==id && value.Length<=200 && value.IndexOf((char)92,4)<0)return value;
        }
        return "";
    }
    public static Device Identify(string instance){
        var d=new Device();
        Match m=Regex.Match(instance??"",@"^PCI\\VEN_1002&DEV_(9920|9922|9923|9924)(?=&|\\|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        if(!m.Success)return d;
        d.Id=m.Groups[1].Value;d.Instance=instance;
        switch(d.Id){
            case "9920":d.Name="PS4 Fat   /   CUH-10xx or 11xx";break;
            case "9922":d.Name="PS4 Fat   /   CUH-12xx";break;
            case "9923":d.Name="PS4 Slim   /   CUH-2xxx";break;
            case "9924":d.Name="PS4 Pro   /   CUH-7xxx";break;
        }
        return d;
    }
    [DllImport("kernel32.dll")] static extern uint GetSystemFirmwareTable(uint provider,uint id,byte[] buffer,uint size);
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int type,ref Integrity value,int size,out int written);
    [StructLayout(LayoutKind.Sequential)] struct Integrity {internal int Length, Options;}
    static byte[] Table(string signature){
        uint id=BitConverter.ToUInt32(Encoding.ASCII.GetBytes(signature),0);
        uint size=GetSystemFirmwareTable(0x41435049,id,null,0);
        if(size<36 || size>1048576)return null;
        var data=new byte[size];
        return GetSystemFirmwareTable(0x41435049,id,data,size)==size?data:null;
    }
    internal static string MarkerOf(byte[] table){
        if(table==null || table.Length<36 || BitConverter.ToUInt32(table,4)!=table.Length)return "";
        int checksum=0;foreach(byte v in table)checksum+=v;
        if((checksum&255)!=0)return "";
        string sig=Encoding.ASCII.GetString(table,0,4),oem=Encoding.ASCII.GetString(table,10,6),tag=Encoding.ASCII.GetString(table,16,8);
        if(sig=="PS4F" && oem=="PS4UEF" && tag=="PS4GPUFW" && table.Length>36)return sig;
        if(sig=="MCFG" && oem=="PS4EFI" && tag=="PS4MCFG ")return sig;
        if(sig=="APIC" && oem=="PS4EFI" && tag=="PS4MADT ")return sig;
        if(sig=="DSDT" && oem=="PS4EDK" && tag=="PS4DSDT ")return sig;
        return "";
    }
    [DllImport("LiverpoolGpu.dll")] static extern int VerifyStore(byte[] data,int size,uint pci);
    internal void CheckStore(byte[] data){
        Firmware=false;StoreStatus="PS4F missing";
        if(!Found || data==null)return;
        int code=VerifyStore(data,data.Length,(Convert.ToUInt32(Id,16)<<16)|0x1002u);
        Firmware=code==0;
        if(Firmware)StoreStatus=(Liverpool?"Liverpool":"Gladius")+" PS4F headers valid (8/8)";
        else StoreStatus=code==35?"PS4F RLC size mismatch":"Invalid PS4F (check "+code+")";
    }
    // Use the Configuration Manager API even on images without WMI.
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out uint size,string filter,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter,[Out] char[] ids,uint size,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node,string id,uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Status(out uint status,out uint problem,uint node,uint flags);
    public static Device Scan(){
        const string display="{4d36e968-e325-11ce-bfc1-08002be10318}";
        // Enumerate present PCI nodes so Windows Code 28 is visible even if the
        // display class has not been assigned. Require display identity below.
        const uint flags=0x1|0x100; // ENUMERATOR | PRESENT
        uint count;var d=new Device();
        if(CM_Get_Device_ID_List_SizeW(out count,"PCI",flags)!=0 || count<1 || count>1048576)return new Device{Name="Display enumeration failed"};
        char[] ids=new char[count];
        if(CM_Get_Device_ID_ListW("PCI",ids,count,flags)!=0)return new Device{Name="Display list changed. Refresh to retry"};
        foreach(string id in new string(ids).Split('\0')){
            var next=Identify(id);
            if(!next.Found)continue;
            if(d.Found)return new Device{Ambiguous=true,Name="Conflicting PS4 hardware IDs"};
            d=next;uint node,status,problem;
            if(CM_Locate_DevNodeW(out node,id,0)==0 && CM_Get_DevNode_Status(out status,out problem,node,0)==0){
                d.DeviceProblem=problem;d.Healthy=(status&8)!=0 && problem==0;
            }
            using(var dev=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+d.Instance)){
                if(dev!=null)d.Service=Convert.ToString(dev.GetValue("Service",""));
                if(dev!=null)d.Hardware=HardwareId(d.Id,dev.GetValue("HardwareID") as string[]);
                string key=dev==null?null:dev.GetValue("Driver") as string;
                d.HasDriverKey=dev!=null && dev.GetValue("Driver")!=null;
                if(dev==null)return new Device{Name="PCI device details unavailable"};
                if(!String.Equals(dev.GetValue("ClassGUID") as string,display,StringComparison.OrdinalIgnoreCase)){
                    string[] idsForClass=dev.GetValue("CompatibleIDs") as string[];
                    if(!d.MissingPackage || idsForClass==null || !Array.Exists(idsForClass,
                        item=>item.StartsWith(@"PCI\CC_03",StringComparison.OrdinalIgnoreCase)))
                        return new Device{Name="Unconfirmed PCI display class"};
                }
                if(key!=null) using(var drv=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\"+key)){
                    if(drv!=null)d.Version=Convert.ToString(drv.GetValue("DriverVersion"));
                    d.Bound=drv!=null && d.Healthy && d.Service.Equals(d.Target,StringComparison.OrdinalIgnoreCase);
                    if(drv!=null && (d.Service.Equals("ps4gpu",StringComparison.OrdinalIgnoreCase) || d.Service.Equals("ps4dod",StringComparison.OrdinalIgnoreCase)))
                        d.ReadHandoff(drv.GetValue("Ps4GpuHandoff") as byte[]);
                    if(drv!=null && (d.Bound || d.HasRecoveryRecords))d.ReadStart(drv.GetValue("Ps4DisplayStart") as byte[]);
                    if(drv!=null && d.Wddm && d.Service.Equals("ps4gpu",StringComparison.OrdinalIgnoreCase)){
                        d.DriverKey=key;
                        object stage=drv.GetValue("Ps4GpuStage");
                        d.Stage=stage is int && (int)stage>=0 && (int)stage<=8?stage.ToString():"unknown";
                        d.ReadEngine(drv.GetValue("Ps4EngineStart") as byte[]);
                        d.ReadGuard(drv);d.ReadComponents(drv);
                    }
                    if(drv!=null && d.Id=="9924" && !d.Pro3D)
                        d.PendingCopy=Object.Equals(drv.GetValue("GladiusCopyOnce"),CopyOnce);
                    if(drv!=null && d.ProDisplayService){
                        var probe=drv.GetValue("GladiusLastProbe") as byte[];
                        d.ProReport=ReadProReport(probe);d.CopyReady=ValidProbe(probe);d.DriverKey=key;
                        d.ObserveCopy(drv.GetValue("GladiusLastCopy") as byte[]);
                    }
                    if(drv!=null){d.Version=Convert.ToString(drv.GetValue("DriverVersion"));d.Inf=Convert.ToString(drv.GetValue("InfPath"));}
                }
            }
        }
        if(!d.Found)return d;
        foreach(string sig in new[]{"PS4F","MCFG","APIC","DSDT"}){
            var table=Table(sig);
            if(sig=="PS4F") {d.CheckStore(table);if(!d.Firmware)continue;}
            d.Marker=MarkerOf(table); if(d.Marker!="")break;
        }

        int written;var ci=new Integrity{Length=8};
        d.TestMode=NtQuerySystemInformation(103,ref ci,8,out written)>=0 && (ci.Options&2)!=0;
        int build;d.SupportedOS=Environment.Is64BitOperatingSystem && Int32.TryParse(Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","0")),out build) && build>=19041;
        return d;
    }
    public string Summary(){
        if(ProOnly && (!Found || Excluded))return "Requires PS4 Pro    /    CUH-7xxx    /    1002:9924";
        if(!Found)return "Supported families    /    PS4 Fat, Slim and Pro";
        return "1002:"+Id+"    /    "+(Edk?"42EDK II ("+Marker+")":"Firmware unconfirmed")+"    /    "+(Bound?Service+" "+Version+(Wddm?"   /   "+SavedStage:""):Liverpool?"Liverpool WDDM":"Display only");
    }
    public string PackageDirectory(){
        if(!Found || Ambiguous || Excluded)throw new InvalidOperationException("No unique PS4 display adapter.");
        if(Liverpool)return Gpu.Package();
        return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","Gladius",Id,Select3D?"Render":""));
    }
}
