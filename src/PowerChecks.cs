using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

internal static class PowerChecks {
    // No real scheme writes in --self-test. Exercise the same Begin, Restore,
    // Recover and marker I/O that the launch path uses.
    sealed class Model : IPowerPlans {
        internal readonly Guid original=Guid.NewGuid(),copy=Guid.NewGuid(),other=Guid.NewGuid();
        internal Guid current;
        internal string label;
        internal int actions,fail;
        internal bool exists,ignoreWrites,changeActive;
        internal readonly Dictionary<Guid,uint> settings=new Dictionary<Guid,uint>();
        internal Model(){current=original;settings[GamePower.Min]=95;settings[GamePower.Max]=100;settings[GamePower.Frequency]=0;}
        void Step(){if(++actions==fail)throw new IOException("Mock power API failure");}
        public Guid Active(){Step();return current;}
        public Guid Duplicate(Guid source){Step();if(source!=original || exists)throw new Exception("Wrong source plan");exists=true;return copy;}
        public string Name(Guid id){Step();if(id!=copy || !exists)throw new System.ComponentModel.Win32Exception(2);return label;}
        public void Name(Guid id,string name){Step();if(id!=copy)throw new Exception("Renamed unrelated plan");label=name;}
        public uint Read(Guid id,Guid key){Step();return settings[key];}
        public void Write(Guid id,Guid key,uint value){
            Step();if(id!=copy || current==copy || !exists)throw new Exception("Write to unowned or active plan");
            if(!ignoreWrites)settings[key]=value;
            if(changeActive)current=other;
        }
        public void Activate(Guid id){Step();if(id==other || current==other)throw new Exception("Overrode a manual change");current=id;}
        public void Remove(Guid id){Step();if(id!=copy || id==current || !exists)throw new Exception("Removed unrelated plan");exists=false;}
    }
    static bool Blocked(Action act){
        try{act();return false;}
        catch(IOException){return true;}catch(InvalidOperationException){return true;}catch(InvalidDataException){return true;}
    }
    internal static void Run(string root,Action<bool,string> check){
        string file=Path.Combine(root,"power-test.pending");
        var cpu=new CpuClocks.Cpu[8];uint min,max,available;
        for(uint i=0;i<cpu.Length;i++)cpu[i]=new CpuClocks.Cpu{Number=i,Max=2133,Limit=2100,Current=(i+1)*250};
        check(Marshal.SizeOf(typeof(CpuClocks.Cpu))==24 && CpuClocks.Decode(cpu,out min,out max,out available) && min==250 && max==2000 && available==2100,"Decode eight CPU power records");
        cpu[7].Limit=1700;
        check(CpuClocks.Decode(cpu,out min,out max,out available) && !GamePower.Eligible("9924",4,available,8),"One lower OS ceiling disables Pro target");
        cpu[7].Number=0;
        check(!CpuClocks.Decode(cpu,out min,out max,out available),"Reject duplicate logical CPU records");
        foreach(string id in new[]{"9920","9922","9923","9924","FFFF"}){
            bool pro=id=="9924";
            check(GamePower.Eligible(id,4,2100,8)==pro && !GamePower.Eligible(id,4,2099,8) && !GamePower.Eligible(id,4,2100,9) &&
                !GamePower.Eligible(id,3,0,8) && GamePower.Eligible(id,1,1600,7)==(id!="FFFF"),"Model-locked CPU ceiling "+id);
        }
        var untouched=new Model();
        check(GamePower.Begin(untouched,file,"9924",0,0,0)==null && Blocked(()=>GamePower.Begin(untouched,file,"9923",4,2100,8)) &&
            untouched.actions==0 && !File.Exists(file),"Default and unsupported CPU policies leave Windows alone");
        for(int mode=1;mode<=4;mode++){
            var mock=new Model();
            var lease=GamePower.Begin(mock,file,"9924",mode,2100,8);
            int calls=mock.actions;
            check(mock.current==mock.copy && mock.settings[GamePower.Min]<=mock.settings[GamePower.Max] &&
                mock.settings[GamePower.Max]==GamePower.Percent(mode) && mock.settings[GamePower.Frequency]==(mode==4?2100u:0u) &&
                File.Exists(file),"Read back temporary policy "+GamePower.Options[mode]);
            if(mode==1 || mode==4)GamePower.Recover(mock,file);else lease.Restore();
            check(mock.current==mock.original && !mock.exists && !File.Exists(file),"Restore original scheme on exit or startup "+mode);
            int failures=0;
            for(int step=1;step<=calls;step++){
                var broken=new Model{fail=step};
                if(!Blocked(()=>GamePower.Begin(broken,file,"9924",mode,2100,8)) || broken.current!=broken.original || broken.exists || File.Exists(file))failures++;
            }
            check(failures==0,"Rollback after each of "+calls+" simulated API failures for mode "+mode);
        }
        var changed=new Model();var session=GamePower.Begin(changed,file,"9924",4,2100,8);
        changed.current=changed.other;session.Restore();
        check(!changed.exists && changed.current==changed.other && !File.Exists(file),"Honor external power plan changes");
        var raced=new Model{changeActive=true};
        check(Blocked(()=>GamePower.Begin(raced,file,"9924",4,2100,8)) && !raced.exists && raced.current==raced.other,"Decline to override a manual selection during activation");
        var ignored=new Model{ignoreWrites=true};
        check(Blocked(()=>GamePower.Begin(ignored,file,"9924",4,2100,8)) && !ignored.exists && ignored.current==ignored.original,"Failed readback leaves original CPU policy active");
        var renamed=new Model();GamePower.Begin(renamed,file,"9924",2,2100,8);
        string expected=renamed.label;renamed.label="Unrelated";
        check(Blocked(()=>GamePower.Recover(renamed,file)) && renamed.exists && File.Exists(file),"Never delete an unrecognized temporary scheme");
        renamed.label=expected;GamePower.Recover(renamed,file);
        File.WriteAllText(file,changed.other.ToString("N")+"|"+changed.other.ToString("N"));
        check(Blocked(()=>GamePower.Recover(changed,file)) && changed.current==changed.other,"Reject matching original and temporary plan IDs");File.Delete(file);
        var host=new CpuClocks();host.Read();host.Read();
        check(host.Count<=64 && Array.TrueForAll(host.Loads,x=>x>=-1 && x<=100),"Read-only Windows processor sample    "+host.Summary);
        try{
            var windows=new WindowsPlans();var plan=windows.Active();
            check(windows.Read(plan,GamePower.Max)<=100 && windows.Read(plan,GamePower.Min)<=100,"Read-only Windows power policy");
        }catch(System.ComponentModel.Win32Exception){check(true,"Windows power policy unavailable on this image");}
        catch(DllNotFoundException){check(true,"Power management library unavailable");}
        catch(EntryPointNotFoundException){check(true,"Power management settings unavailable");}
    }
}
