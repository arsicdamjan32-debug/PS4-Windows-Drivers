using System;
using System.IO;
using System.Management;
using System.Text;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

internal class Device {
    public string Name="No PS4 graphics device detected", Service="", Version="", Stage="unknown", Id="", Instance="", Marker="", Inf="", Hardware="";
    public bool Bound,Firmware,Ambiguous,TestMode,SupportedOS;
    public bool Found {get{return Id.Length!=0;}}
    public bool Edk {get{return Found && Marker.Length>0 && !Ambiguous;}}
    public bool Liverpool {get{return Id=="9920" || Id=="9922" || Id=="9923";}}
    internal const int CopyOnce=unchecked((int)0x99240301u);
    public bool PendingCopy,CopyReady;
    public string CopyReport="",DriverKey="";
    public bool CanCopy {get{return Edk && SupportedOS && Current && Id=="9924" && Firmware && TestMode && CopyReady && !PendingCopy;}}
    internal static bool ValidProbe(byte[] data){
        return data!=null && data.Length==40 && ReadProReport(data)!="" && BitConverter.ToUInt32(data,16)==2 &&
            BitConverter.ToUInt32(data,20)==1 && BitConverter.ToUInt32(data,28)==1 && BitConverter.ToUInt32(data,32)==2;
    }
    internal static string ReadCopy(byte[] data){
        if(data==null || data.Length!=24 || BitConverter.ToInt32(data,0)!=CopyOnce)return "";
        uint state=BitConverter.ToUInt32(data,4),moves=BitConverter.ToUInt32(data,8),fills=BitConverter.ToUInt32(data,12);
        long stamp=BitConverter.ToInt64(data,16);
        if(state>8 || stamp<=0 || (state<6 && (moves!=0 || fills!=0)))return "";
        string[] states={"CPU display","Display handoff or MSI check failed","Gladius firmware check failed","VRAM or BAR check failed",
            "SDMA0 unavailable or busy","SDMA self-test incomplete or failed","SDMA self-test passed","SDMA stopped","SDMA transfer failed, CPU fallback"};
        try{return states[state]+"    /    "+moves+" moves    "+fills+" fills    /    "+DateTime.FromFileTimeUtc(stamp).ToString("u");}
        catch(ArgumentOutOfRangeException){return "";}
    }
    public string ProReport="", StartReport="", LastStart="", StartFrames="", StartVolume="";
    public bool Current {get{return Bound && Version==(Liverpool?"1.0.5.0":"1.0.0.5");}}
    // This historical record never authorizes a driver change or a game launch.
    internal void ReadStart(byte[] data){
        StartReport=LastStart=StartFrames=StartVolume="";
        if(!Found || data==null || data.Length!=72 || BitConverter.ToUInt32(data,0)!=0x50533401u ||
           BitConverter.ToUInt32(data,4)!=((Convert.ToUInt32(Id,16)<<16)|0x1002u))return;
        uint state=BitConverter.ToUInt32(data,8), code=BitConverter.ToUInt32(data,12), level=BitConverter.ToUInt32(data,16);
        uint width=BitConverter.ToUInt32(data,20), height=BitConverter.ToUInt32(data,24), pitch=BitConverter.ToUInt32(data,28);
        long stamp=BitConverter.ToInt64(data,32);
        ulong frames=BitConverter.ToUInt64(data,40), regions=BitConverter.ToUInt64(data,48), copies=BitConverter.ToUInt64(data,56), bytes=BitConverter.ToUInt64(data,64);
        if(state<1 || state>6 || level>8 || (!Liverpool && level!=0) || stamp<=0 || copies>regions)return;
        DateTime utc;try{utc=DateTime.FromFileTimeUtc(stamp);}catch(ArgumentOutOfRangeException){return;}
        bool started=state==2 || state==3 || state==6;
        if(started && (width==0 || width>4096 || height==0 || height>4096 || pitch<width*4 || pitch>65536))return;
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
    public string StoreStatus="PS4F missing";
    public bool OldDisplay {get{return Healthy && Service.Equals("ps4dod",StringComparison.OrdinalIgnoreCase) && (Version=="1.0.0.1" || (Id=="9924" && (Version=="1.0.0.2" || Version=="1.0.0.3" || Version=="1.0.0.4")));}}
    public bool OldLiverpool {get{return Bound && Liverpool && (Version=="1.0.4.0" || Version=="1.0.3.0" || (Id=="9923" && (Version=="1.0.2.0" || Version=="1.0.2.1")));}}
    public bool Upgrade {get{return OldDisplay || (OldLiverpool && Stage=="0");}}
    public bool CanArm {get{return CanRender && SupportedOS && Current && Firmware && TestMode;}}
    public bool CanRender {get{return Liverpool && Bound && Edk;}}
    public string Target {get{return Liverpool?"ps4gpu":"ps4dod";}}
    public string Reason {
        get {
            if(Ambiguous) return "Multiple PS4 display devices found. Installation is blocked.";
            if(!Found) return "Offline mode. Open this panel in Windows on your PS4 to detect the model.";
            if(!Edk) return "No matching 42EDK II ACPI table. Installation is blocked.";
            if(!SupportedOS) return "Requires Windows x64 build 19041 or newer.";
            if(OldLiverpool && Stage!="0")return "Select Stage 0 and restart before updating this Liverpool driver.";
            if(Bound && !Upgrade && Liverpool && !Firmware)return StoreStatus+". Stage 8 requires matching GPU firmware.";
            if(Bound && !Upgrade) return Liverpool?"Use the draw test after stage 8 and two restarts to confirm acceleration.":PendingCopy?"One SDMA test is queued. Restart once to try it.":CanCopy?"Optional SDMA desktop test available. 3D games are unsupported.":"CPU display fallback. Check PS4F, MSI and the last probe. No Pro 3D support.";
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
    public static Device Scan(){
        var d=new Device();
        using(var search=new ManagementObjectSearcher("SELECT DeviceID,Service,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE Present=True AND PNPClass='Display'"))
        using(var rows=search.Get())foreach(ManagementObject row in rows){
            var next=Identify(Convert.ToString(row["DeviceID"]));
            if(!next.Found) continue;
            if(d.Found)return new Device{Ambiguous=true,Name="Conflicting PS4 hardware IDs"};
            d=next;d.Service=Convert.ToString(row["Service"]);
            d.Healthy=Convert.ToString(row["ConfigManagerErrorCode"])=="0";
            d.Bound=d.Healthy && d.Service.Equals(d.Target,StringComparison.OrdinalIgnoreCase);
            using(var dev=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+d.Instance)){
                if(dev!=null)d.Hardware=HardwareId(d.Id,dev.GetValue("HardwareID") as string[]);
                string key=dev==null?null:dev.GetValue("Driver") as string;
                if(key!=null) using(var drv=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\"+key)){
                    if(drv!=null && d.Service.Equals(d.Target,StringComparison.OrdinalIgnoreCase))d.ReadStart(drv.GetValue("Ps4DisplayStart") as byte[]);
                    if(drv!=null && d.Id=="9924" && d.Service.Equals(d.Target,StringComparison.OrdinalIgnoreCase)){
                        var probe=drv.GetValue("GladiusLastProbe") as byte[];
                        d.ProReport=ReadProReport(probe);d.CopyReady=ValidProbe(probe);d.DriverKey=key;
                        d.CopyReport=ReadCopy(drv.GetValue("GladiusLastCopy") as byte[]);
                        d.PendingCopy=Object.Equals(drv.GetValue("GladiusCopyOnce"),CopyOnce);
                    }
                    if(drv!=null){d.Version=Convert.ToString(drv.GetValue("DriverVersion"));d.Stage=Convert.ToString(drv.GetValue("Ps4GpuStage","unknown"));d.Inf=Convert.ToString(drv.GetValue("InfPath"));}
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
        if(!Found)return "Supported families    /    PS4 Fat, Slim and Pro";
        return "1002:"+Id+"    /    "+(Edk?"42EDK II ("+Marker+")":"Firmware unconfirmed")+"    /    "+(Bound?Service+" "+Version+(Liverpool?"   Requested "+Stage:""):Liverpool?"Liverpool WDDM":"Display only");
    }
    public string PackageDirectory(){
        if(!Found || Ambiguous)throw new InvalidOperationException("No unique PS4 display adapter.");
        if(Liverpool)return Gpu.Package();
        return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","Gladius",Id));
    }
}
