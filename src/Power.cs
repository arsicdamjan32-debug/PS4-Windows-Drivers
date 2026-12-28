using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// Windows reports policy and estimated frequency, not an on-die frequency
// measurement. No direct MSR, voltage, SMU, ACPI or southbridge accesses.
internal sealed class CpuClocks {
    [StructLayout(LayoutKind.Sequential)] internal struct Cpu {
        internal uint Number,Max,Current,Limit,MaxIdle,Idle;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Times {
        internal long Idle,Kernel,User,Reserved1,Reserved2;
        internal uint Reserved3;
    }
    [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level,IntPtr input,uint length,[Out] Cpu[] data,uint bytes);
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int level,[Out] Times[] data,uint bytes,out uint result);
    [DllImport("kernel32.dll")] static extern uint GetActiveProcessorCount(ushort group);
    Cpu[] readings;
    Times[] times,previous;
    internal int[] Loads {get;private set;}
    internal CpuHistory History {get;private set;}
    internal int Count {get{return readings.Length;}}
    internal bool Valid {get;private set;}
    internal uint Highest,Lowest,Headroom,Peak;
    bool history;
    static int VisibleCount(){
        uint count=GetActiveProcessorCount(0xffff);
        return count<=64?(int)count:0; // group-dependent topology is out of scope here
    }
    internal CpuClocks(){Configure(VisibleCount());}
    void Configure(int count){
        History=new CpuHistory(count,System.Diagnostics.Stopwatch.Frequency);
        history=Valid=false;Highest=Lowest=Peak=Headroom=0;
        readings=new Cpu[count];times=new Times[count];previous=new Times[count];Loads=new int[count];
        for(int i=0;i<Count;i++)Loads[i]=-1;
    }
    internal static bool Decode(Cpu[] source,out uint lowest,out uint highest,out uint available){
        available=lowest=UInt32.MaxValue;highest=0;
        if(source==null || source.Length==0 || source.Length>64)return false;
        for(int i=0;i<source.Length;i++){
            var cpu=source[i];
            if(cpu.Number!=i || cpu.Max<100 || cpu.Max>10000 || cpu.Current>10000 || cpu.Limit>10000)return false;
            available=Math.Min(available,Math.Min(cpu.Max,cpu.Limit));
            highest=Math.Max(cpu.Current,highest);
            if(cpu.Current>0)lowest=Math.Min(cpu.Current,lowest);
        }
        if(highest==0)lowest=0;
        return true;
    }
    internal void ResetWindow(){History.Clear();Peak=0;history=false;}
    internal void Read(bool immediate=false){
        int count=VisibleCount();
        if(count!=Count)Configure(count);
        if(count==0)return;
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        // A modal view can be open during the main sampling timer. Reuse the
        // last reading instead of shortening the load interval to a few ms.
        if(!immediate && History.Size>0){
            long age=now-History.Tick(History.Size-1);
            if(age>=0 && age<History.Frequency/2)return;
        }
        Valid=false;
        try{
            if(CallNtPowerInformation(11,IntPtr.Zero,0,readings,(uint)Count*24)==0)
                Valid=Decode(readings,out Lowest,out Highest,out Headroom);
        }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
        if(!Valid)Highest=Lowest=Headroom=0;
        bool continuous=History.Begin(now);
        Peak=continuous?Math.Max(Peak,Highest):Highest;
        uint length,bytes=(uint)Count*48;
        bool fresh=NtQuerySystemInformation(8,times,bytes,out length)>=0 && length==bytes;
        for(int i=0;i<Count;i++){
            var p=CpuHistory.Measure(previous[i],times[i],Valid?readings[i].Current:0,continuous && fresh && history);
            History.Set(i,p);Loads[i]=p.Busy;
            previous[i]=times[i];
        }
        history=fresh;
    }
    internal string Core(int i){
        if(i<0 || i>=Count)return "Unavailable";
        string load=Loads[i]<0?"—":Loads[i]+"%";
        return (Valid && readings[i].Current>0?readings[i].Current+" MHz":"—")+"     "+load;
    }
    internal string Summary {
        get{return !Valid?"CPU power data unavailable":String.Format(CultureInfo.InvariantCulture,
            "Windows CPU   {0}    /    lowest reported ceiling   {1}    /    session high   {2}",
            Highest==0?"—":Lowest==Highest?Highest+" MHz":Lowest+"–"+Highest+" MHz",Headroom>0?Headroom+" MHz":"—",Peak>0?Peak+" MHz":"—");}
    }
}

// New trials switch between existing plans. Remove is used only to clean up
// a validated duplicate created by an older Liverpool release.
internal interface IPowerPlans {
    bool OnAc();
    Guid Active();
    bool CanSwitch();
    string Name(Guid id);
    uint Read(Guid id,Guid setting);
    void Activate(Guid id);
    void Remove(Guid id);
}
internal sealed class WindowsPlans : IPowerPlans {
    // SDK winnt.h GUID_PROCESSOR_SETTINGS_SUBGROUP.
    static readonly Guid processor=new Guid("54533251-82be-4824-96c1-47b60b740d00");
    [DllImport("powrprof.dll")] static extern int PowerGetActiveScheme(IntPtr root,out IntPtr id);
    [DllImport("powrprof.dll")] static extern int PowerEnumerate(IntPtr root,IntPtr scheme,IntPtr subgroup,int access,uint index,out Guid id,ref uint bytes);
    [DllImport("powrprof.dll")] static extern int PowerSettingAccessCheck(int access,IntPtr setting);
    [DllImport("powrprof.dll")] static extern int PowerSetActiveScheme(IntPtr root,ref Guid id);
    [DllImport("powrprof.dll")] static extern int PowerDeleteScheme(IntPtr root,ref Guid id);
    [DllImport("powrprof.dll")] static extern int PowerReadACValueIndex(IntPtr root,ref Guid id,ref Guid sub,ref Guid setting,out uint value);
    [DllImport("powrprof.dll")] static extern int PowerReadFriendlyName(IntPtr root,ref Guid id,IntPtr sub,IntPtr setting,[Out] byte[] data,ref uint size);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);
    static readonly IntPtr none=IntPtr.Zero;
    static void Ensure(int error){if(error!=0)throw new Win32Exception(error);}
    static Guid ReadGuid(IntPtr pointer){
        if(pointer==none)throw new IOException("The Windows power plan identifier is unavailable.");
        try{return (Guid)Marshal.PtrToStructure(pointer,typeof(Guid));}finally{LocalFree(pointer);}
    }
    public bool OnAc(){return System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus==System.Windows.Forms.PowerLineStatus.Online;}
    public Guid Active(){IntPtr p;Ensure(PowerGetActiveScheme(none,out p));return ReadGuid(p);}
    // powrprof.h POWER_DATA_ACCESSOR. Enumerate only on explicit visits.
    public bool CanSwitch(){return PowerSettingAccessCheck(19,none)==0;}
    internal static Guid[] Available(){
        var result=new System.Collections.Generic.List<Guid>();
        for(uint index=0;index<128;index++){
            uint size=16;Guid id;
            int rc=PowerEnumerate(none,none,none,16,index,out id,ref size);
            if(rc==259)return result.ToArray(); // ERROR_NO_MORE_ITEMS
            Ensure(rc);
            if(size!=16 || id==Guid.Empty || result.Contains(id))throw new InvalidDataException("Invalid Windows plan list.");
            result.Add(id);
        }
        throw new InvalidDataException("Too many Windows plans. Choose a plan in Power Options.");
    }
    public string Name(Guid id){
        var bytes=new byte[512];uint size=(uint)bytes.Length;
        Ensure(PowerReadFriendlyName(none,ref id,none,none,bytes,ref size));
        if(size<2 || size>bytes.Length || (size&1)!=0)throw new InvalidDataException("Invalid power plan name.");
        return Encoding.Unicode.GetString(bytes,0,(int)size).TrimEnd('\0');
    }
    public uint Read(Guid id,Guid setting){uint value;Guid sub=processor;Ensure(PowerReadACValueIndex(none,ref id,ref sub,ref setting,out value));return value;}
    public void Activate(Guid id){Ensure(PowerSetActiveScheme(none,ref id));}
    public void Remove(Guid id){Ensure(PowerDeleteScheme(none,ref id));}
}

internal sealed class GamePower {
    // SDK winnt.h GUID_PROCESSOR_THROTTLE_{MINIMUM,MAXIMUM} and GUID_PROCESSOR_FREQUENCY_LIMIT.
    internal static readonly Guid Min=new Guid("893dee8e-2bef-41e0-89c6-b55d0929964c"),Max=new Guid("bc5038f7-23e0-4960-96da-33abaf5935ec"),
        Frequency=new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e100");
    const int Pro=4; // Legacy v2 journal, never a new frequency request.
    internal static uint Percent(int mode){return mode==1?80u:mode==2?90u:100u;}
    readonly IPowerPlans api;
    readonly string path;
    readonly Guid original,temporary;
    FileStream owner;
    bool existing;int mode;uint minimum;
    internal string Summary {get{return "Previous    "+original+Environment.NewLine+"Selected    "+temporary;}}
    GamePower(IPowerPlans plans,string marker,Guid source,Guid copy){
        if(source==Guid.Empty || copy==Guid.Empty || source==copy)throw new InvalidDataException("Invalid temporary plan identity.");
        api=plans;path=marker;original=source;temporary=copy;
    }
    string Label {get{return "Liverpool session "+temporary.ToString("N")+" from "+original.ToString("N");}}
    // The exclusive handle is the live owner's lease. A second panel cannot
    // mistake it for a crash, and a process exit releases it without a PID check.
    // Legacy records describe a duplicate. A v3 record names two existing
    // schemes. Neither may be removed during v3 recovery.
    static GamePower Load(IPowerPlans api,string path){
        var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None);
        try{
            if(file.Length!=65 && file.Length!=68 && file.Length!=74)throw new InvalidDataException("Invalid power recovery record.");
            var data=new byte[file.Length];int read=0;
            while(read<data.Length){
                int n=file.Read(data,read,data.Length-read);if(n==0)throw new EndOfStreamException();read+=n;
            }
            string text=Encoding.ASCII.GetString(data);
            string[] fields=text.Split('|');bool legacy=data.Length==65;
            int offset=legacy?0:1;Guid source,copy;
            if(fields.Length!=(legacy?2:data.Length==68?3:5) || !Guid.TryParseExact(fields[offset],"N",out source) || !Guid.TryParseExact(fields[offset+1],"N",out copy))
                throw new InvalidDataException("Invalid recovery identifiers.");
            var lease=new GamePower(api,path,source,copy);
            lease.existing=data.Length==68;
            if(lease.existing && text!=lease.Record)throw new InvalidDataException("Invalid plan selection recovery record.");
            if(!legacy && !lease.existing && (fields[0]!="v2" || !int.TryParse(fields[3],NumberStyles.None,CultureInfo.InvariantCulture,out lease.mode) ||
                lease.mode<1 || lease.mode>Pro || !uint.TryParse(fields[4],NumberStyles.None,CultureInfo.InvariantCulture,out lease.minimum) ||
                lease.minimum>Percent(lease.mode) || text!=lease.Record))throw new InvalidDataException("Invalid CPU policy recovery record.");
            lease.owner=file;return lease;
        }catch{file.Dispose();throw;}
    }
    string Record {get{return existing?"v3|"+original.ToString("N")+"|"+temporary.ToString("N"):String.Format(CultureInfo.InvariantCulture,"v2|{0:N}|{1:N}|{2}|{3:000}",original,temporary,mode,minimum);}}
    void Save(){
        var bytes=Encoding.ASCII.GetBytes(Record);
        owner=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        owner.Write(bytes,0,bytes.Length);owner.Flush(true);
    }
    internal void LeaveForRecovery(){if(owner!=null){owner.Dispose();owner=null;}}
    string Complete(string result){LeaveForRecovery();File.Delete(path);return result;}
    bool Matches(){
        return mode==0 || (api.Read(temporary,Min)==minimum && api.Read(temporary,Max)==Percent(mode) && (mode!=Pro || api.Read(temporary,Frequency)==2100));
    }
    internal static GamePower Begin(IPowerPlans api,string path,PowerChoice choice){
        if(choice==null)return null;
        if(File.Exists(path))throw new InvalidOperationException("Earlier power plan recovery is still pending. Use CPU > Clocks.");
        var session=new GamePower(api,path,choice.Original,choice.Selected){existing=true};
        choice.Validate(api,false);
        bool activating=false;
        try{
            session.Save(); // Exclusive journal is durable before any machine change.
            choice.Validate(api,false);
            activating=true;api.Activate(choice.Selected);
            choice.Validate(api,true);
            return session;
        }catch{
            try{
                if(activating)session.Restore();
                else if(session.owner!=null)session.Complete("");
            }finally{session.LeaveForRecovery();}
            throw;
        }
    }
    internal bool TrialActive(){return owner!=null && api.OnAc() && api.Active()==temporary;}
    internal string Restore(){
        if(owner==null)throw new InvalidOperationException("This session no longer owns the temporary plan. Retry recovery from CPU > Clocks.");
        if(existing){
            if(api.Active()!=temporary)return Complete("Kept the current Windows plan. No plan settings were edited.");
            try{
                if(!api.CanSwitch() || String.IsNullOrWhiteSpace(api.Name(original)))throw new IOException("The previous plan is unavailable or blocked by policy.");
                if(api.Active()!=temporary)return Complete("Kept your new Windows plan.");
                api.Activate(original);
                if(api.Active()!=original)throw new IOException("Windows did not confirm the previous plan.");
            }catch(Win32Exception ex){throw new IOException("Previous plan missing or unavailable. Select a plan in Power Options before retrying.",ex);}
            return Complete("Original Windows plan restored and verified. Both plans kept.");
        }
        // Only older releases created a private scheme. Never send a v3
        // selection down the path that deletes a verified legacy duplicate.
        string name;
        try{name=api.Name(temporary);}
        catch(Win32Exception ex){
            // A crash after PowerDeleteScheme but before marker removal.
            if(ex.NativeErrorCode!=2 || api.Active()==temporary)throw;
            return Complete("Temporary CPU plan already removed.");
        }
        if(name!=Label)throw new InvalidDataException("The temporary power plan was renamed. Check Power Options before recovery.");
        if(!Matches())return Complete("The temporary plan was edited outside Liverpool. Your changes and plan were kept.");
        bool restore=api.Active()==temporary;
        if(restore){
            try{api.Activate(original);}
            catch(Win32Exception ex){throw new IOException("Cannot switch back to the previous plan. Select another plan in Power Options, then retry CPU > Clocks > Restore Windows plan.",ex);}
            if(api.Active()!=original)throw new IOException("Windows did not confirm the previous plan. Check Power Options, then retry CPU > Clocks > Restore Windows plan.");
        }
        if(api.Name(temporary)!=Label || !Matches() || api.Active()==temporary)throw new IOException("The temporary plan changed during cleanup. Check Power Options.");
        api.Remove(temporary);
        return Complete(restore?"Original Windows plan restored. Temporary CPU plan removed.":"Kept your current Windows plan. Temporary CPU plan removed.");
    }
    internal static string Recover(IPowerPlans api,string path){
        if(!File.Exists(path))return "";
        GamePower session;
        try{session=Load(api,path);}
        catch(IOException ex){
            if((ex.HResult&0xffff)==32)throw new IOException("Another Liverpool session owns the temporary CPU plan. Close that session first.",ex);
            throw;
        }
        try{return session.Restore();}
        finally{session.LeaveForRecovery();}
    }
}
