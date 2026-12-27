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
    [StructLayout(LayoutKind.Sequential)] struct Times {
        internal long Idle,Kernel,User,Reserved1,Reserved2;
        internal uint Reserved3;
    }
    [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level,IntPtr input,uint length,[Out] Cpu[] data,uint bytes);
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int level,[Out] Times[] data,uint bytes,out uint result);
    [DllImport("kernel32.dll")] static extern uint GetActiveProcessorCount(ushort group);
    readonly Cpu[] readings;
    readonly Times[] times,previous;
    internal readonly int[] Loads;
    internal int Count {get{return readings.Length;}}
    internal bool Valid {get;private set;}
    internal uint Highest,Lowest,Headroom,Peak;
    bool history;
    internal CpuClocks(){
        uint count=GetActiveProcessorCount(0xffff);
        if(count>64)count=0; // group-dependent topology is out of scope here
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
    internal void Read(){
        Valid=false;
        if(Count==0)return;
        try{
            if(CallNtPowerInformation(11,IntPtr.Zero,0,readings,(uint)Count*24)==0)
                Valid=Decode(readings,out Lowest,out Highest,out Headroom);
        }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
        if(!Valid)Highest=Lowest=Headroom=0;
        Peak=Math.Max(Peak,Highest);
        uint length,bytes=(uint)Count*48;
        bool fresh=NtQuerySystemInformation(8,times,bytes,out length)>=0 && length==bytes;
        for(int i=0;i<Count;i++){
            Loads[i]=-1;
            if(fresh && history){
                long total=(times[i].Kernel-previous[i].Kernel)+(times[i].User-previous[i].User);
                long idle=times[i].Idle-previous[i].Idle;
                if(total>0 && idle>=0 && idle<=total)Loads[i]=(int)Math.Round((total-idle)*100.0/total);
            }
            previous[i]=times[i];
        }
        history=fresh;
    }
    internal string Core(int i){
        if(i>=Count)return "Unavailable";
        string load=Loads[i]<0?"—":Loads[i]+"%";
        return (Valid && readings[i].Current>0?readings[i].Current+" MHz":"—")+"     "+load;
    }
    internal string Summary {
        get{return !Valid?"CPU power data unavailable":String.Format(CultureInfo.InvariantCulture,
            "Windows CPU   {0}    /    lowest reported ceiling   {1}    /    session high   {2}",
            Highest==0?"—":Lowest==Highest?Highest+" MHz":Lowest+"–"+Highest+" MHz",Headroom>0?Headroom+" MHz":"—",Peak>0?Peak+" MHz":"—");}
    }
}

// The optional AC policy lives in a duplicate. Never write to an existing plan
// or switch away from a different plan chosen while the game was running.
internal interface IPowerPlans {
    Guid Active();
    Guid Duplicate(Guid original);
    void Name(Guid id,string name);
    string Name(Guid id);
    uint Read(Guid id,Guid setting);
    void Write(Guid id,Guid setting,uint value);
    void Activate(Guid id);
    void Remove(Guid id);
}
internal sealed class WindowsPlans : IPowerPlans {
    // SDK winnt.h GUID_PROCESSOR_SETTINGS_SUBGROUP.
    static readonly Guid processor=new Guid("54533251-82be-4824-96c1-47b60b740d00");
    [DllImport("powrprof.dll")] static extern int PowerGetActiveScheme(IntPtr root,out IntPtr id);
    [DllImport("powrprof.dll")] static extern int PowerDuplicateScheme(IntPtr root,ref Guid source,ref IntPtr id);
    [DllImport("powrprof.dll")] static extern int PowerSetActiveScheme(IntPtr root,ref Guid id);
    [DllImport("powrprof.dll")] static extern int PowerDeleteScheme(IntPtr root,ref Guid id);
    [DllImport("powrprof.dll")] static extern int PowerWriteACValueIndex(IntPtr root,ref Guid id,ref Guid sub,ref Guid setting,uint value);
    [DllImport("powrprof.dll")] static extern int PowerReadACValueIndex(IntPtr root,ref Guid id,ref Guid sub,ref Guid setting,out uint value);
    [DllImport("powrprof.dll")] static extern int PowerWriteFriendlyName(IntPtr root,ref Guid id,IntPtr sub,IntPtr setting,byte[] data,uint size);
    [DllImport("powrprof.dll")] static extern int PowerReadFriendlyName(IntPtr root,ref Guid id,IntPtr sub,IntPtr setting,[Out] byte[] data,ref uint size);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);
    static readonly IntPtr none=IntPtr.Zero;
    static void Ensure(int error){if(error!=0)throw new Win32Exception(error);}
    static Guid ReadGuid(IntPtr pointer){
        if(pointer==none)throw new IOException("The Windows power plan identifier is unavailable.");
        try{return (Guid)Marshal.PtrToStructure(pointer,typeof(Guid));}finally{LocalFree(pointer);}
    }
    public Guid Active(){IntPtr p;Ensure(PowerGetActiveScheme(none,out p));return ReadGuid(p);}
    public Guid Duplicate(Guid original){IntPtr p=none;Ensure(PowerDuplicateScheme(none,ref original,ref p));return ReadGuid(p);}
    public void Name(Guid id,string name){
        var data=Encoding.Unicode.GetBytes(name+"\0");Ensure(PowerWriteFriendlyName(none,ref id,none,none,data,(uint)data.Length));
    }
    public string Name(Guid id){
        var bytes=new byte[512];uint size=(uint)bytes.Length;
        Ensure(PowerReadFriendlyName(none,ref id,none,none,bytes,ref size));
        if(size<2 || size>bytes.Length || (size&1)!=0)throw new InvalidDataException("Invalid power plan name.");
        return Encoding.Unicode.GetString(bytes,0,(int)size).TrimEnd('\0');
    }
    public uint Read(Guid id,Guid setting){uint value;Guid sub=processor;Ensure(PowerReadACValueIndex(none,ref id,ref sub,ref setting,out value));return value;}
    public void Write(Guid id,Guid setting,uint value){Guid sub=processor;Ensure(PowerWriteACValueIndex(none,ref id,ref sub,ref setting,value));}
    public void Activate(Guid id){Ensure(PowerSetActiveScheme(none,ref id));}
    public void Remove(Guid id){Ensure(PowerDeleteScheme(none,ref id));}
}

internal sealed class GamePower {
    // SDK winnt.h GUID_PROCESSOR_THROTTLE_{MINIMUM,MAXIMUM} and GUID_PROCESSOR_FREQUENCY_LIMIT.
    internal static readonly Guid Min=new Guid("893dee8e-2bef-41e0-89c6-b55d0929964c"),Max=new Guid("bc5038f7-23e0-4960-96da-33abaf5935ec"),
        Frequency=new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e100");
    internal static readonly string[] Options={"Windows plan","80% ceiling","90% ceiling","Allow 100%","Pro • 2.1 GHz limit"};
    internal const int Pro=4;
    internal static bool Eligible(string id,int mode,uint headroom,int count){
        if(mode==0)return true;
        if(mode<1 || mode>=Options.Length || count<1 || count>8 || headroom==0 || headroom>10000)return false;
        if(id!="9920" && id!="9922" && id!="9923" && id!="9924")return false;
        return mode!=Pro || (id=="9924" && headroom>=2100);
    }
    internal static uint Percent(int mode){return mode==1?80u:mode==2?90u:100u;}
    readonly IPowerPlans api;
    readonly string path;
    readonly Guid original,temporary;
    internal GamePower(IPowerPlans plans,string marker,Guid source,Guid copy){
        if(source==Guid.Empty || copy==Guid.Empty || source==copy)throw new InvalidDataException("Invalid temporary plan identity.");
        api=plans;path=marker;original=source;temporary=copy;
    }
    string Label {get{return "Liverpool session "+temporary.ToString("N")+" from "+original.ToString("N");}}
    static GamePower Load(IPowerPlans api,string path){
        if(new FileInfo(path).Length!=65)throw new InvalidDataException("Invalid power recovery record.");
        string[] ids=File.ReadAllText(path).Split('|');
        if(ids.Length!=2)throw new InvalidDataException("Invalid recovery identifiers.");
        return new GamePower(api,path,Guid.ParseExact(ids[0],"N"),Guid.ParseExact(ids[1],"N"));
    }
    void Save(){
        var bytes=Encoding.ASCII.GetBytes(original.ToString("N")+"|"+temporary.ToString("N"));
        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            file.Write(bytes,0,bytes.Length);file.Flush(true);
        }
    }
    void Set(Guid setting,uint value){
        api.Write(temporary,setting,value);
        if(api.Read(temporary,setting)!=value)throw new IOException("Windows did not retain the temporary CPU limit.");
    }
    internal static GamePower Begin(IPowerPlans api,string path,string id,int mode,uint headroom,int count){
        if(mode==0)return null;
        if(!Eligible(id,mode,headroom,count))throw new InvalidOperationException("CPU limit unavailable on this model or Windows power policy. Recheck CPU > Clocks.");
        if(File.Exists(path))throw new InvalidOperationException("Earlier power plan recovery is still pending. Use CPU > Clocks.");
        var active=api.Active();
        if(active==Guid.Empty)throw new IOException("No Windows power plan.");
        uint min=api.Read(active,Min),max=api.Read(active,Max),limit=Percent(mode);
        if(min>max || max>100)throw new IOException("Unsupported Windows CPU power policy.");
        if(mode==Pro)api.Read(active,Frequency); // require explicit support before creating a duplicate
        var copy=api.Duplicate(active);
        var session=new GamePower(api,path,active,copy);
        bool saved=false;
        try{
            api.Name(copy,session.Label);
            if(api.Name(copy)!=session.Label)throw new IOException("Cannot verify the temporary plan name.");
            session.Save();saved=true;
            if(min>limit)session.Set(Min,limit);
            session.Set(Max,limit);
            if(mode==Pro)session.Set(Frequency,2100);
            if(api.Active()!=active)throw new IOException("The active power plan changed during launch.");
            api.Activate(copy);
            if(api.Active()!=copy || api.Read(copy,Max)!=limit || (mode==Pro && api.Read(copy,Frequency)!=2100))
                throw new IOException("Windows did not activate the requested CPU policy.");
            return session;
        }catch{
            if(saved)session.Restore();
            else if(api.Active()!=copy)api.Remove(copy);
            throw;
        }
    }
    internal string Restore(){
        if(api.Name(temporary)!=Label)throw new InvalidDataException("The temporary power plan was renamed. Check Power Options before recovery.");
        if(api.Active()==temporary){
            api.Activate(original);
            if(api.Active()==temporary)throw new IOException("Windows did not restore the previous power plan.");
        }
        if(api.Active()==temporary || api.Name(temporary)!=Label)throw new IOException("The temporary plan changed during cleanup.");
        api.Remove(temporary);
        File.Delete(path);
        return "Temporary CPU plan removed.";
    }
    internal static string Recover(IPowerPlans api,string path){
        if(!File.Exists(path))return "";
        var session=Load(api,path);
        try{return session.Restore();}
        catch(Win32Exception ex){
            // A crash after PowerDeleteScheme but before marker removal.
            if(ex.NativeErrorCode!=2 || api.Active()==session.temporary)throw;
            try{api.Name(session.temporary);}catch(Win32Exception missing){if(missing.NativeErrorCode==2){File.Delete(path);return "Temporary CPU plan already removed.";}throw;}
            throw;
        }
    }
}
